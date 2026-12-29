using CryBits.Client.Commands;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Movement;

namespace CryBits.Client.Prediction;

/// <summary>
/// Predicts the local character: each move input is applied at once, and replayed on top of every
/// server position until the server says it processed it.
/// </summary>
public sealed class PredictionQueue
{
    /// <summary>The largest correction that is hidden by smoothing, in world units.</summary>
    /// <remarks>A larger disagreement is a teleport or a wall mistake and snaps the picture at once.</remarks>
    public const int DefaultCorrectionThresholdUnits = WorldUnits.PerTile / 2;

    /// <summary>How long a larger correction is smoothed over.</summary>
    public const int DefaultCorrectionDurationMilliseconds = 150;

    /// <summary>The most unconfirmed inputs kept; older ones are dropped.</summary>
    public const int MaxUnacked = 600;
    private readonly IWallGrid _walls;
    private readonly MovementRules _rules;
    private readonly Func<WalkModifiers>? _modifiers;
    private readonly List<PendingCommand> _unacked = [];
    private readonly int _correctionThresholdUnits;
    private readonly int _correctionDurationMilliseconds;

    /// <summary>Creates the prediction for one character.</summary>
    /// <param name="actor">The local entity.</param>
    /// <param name="start">Where it starts.</param>
    /// <param name="walls">The walls of its map.</param>
    /// <param name="rules">The movement speeds.</param>
    /// <param name="correctionThresholdUnits">The smallest error that is smoothed.</param>
    /// <param name="correctionDurationMilliseconds">How long smoothing takes.</param>
    /// <param name="modifiers">What the character's statuses change about walking right now.</param>
    public PredictionQueue(
        EntityHandle actor,
        in Position start,
        IWallGrid walls,
        in MovementRules rules,
        int correctionThresholdUnits = DefaultCorrectionThresholdUnits,
        int correctionDurationMilliseconds = DefaultCorrectionDurationMilliseconds,
        Func<WalkModifiers>? modifiers = null
    )
    {
        ArgumentNullException.ThrowIfNull(walls);
        ArgumentOutOfRangeException.ThrowIfNegative(correctionThresholdUnits);
        ArgumentOutOfRangeException.ThrowIfNegative(correctionDurationMilliseconds);

        if (actor.IsNone)
        {
            throw new ArgumentOutOfRangeException(nameof(actor), actor, "Prediction needs a real actor.");
        }

        Actor = actor;
        _walls = walls;
        _rules = rules;
        _modifiers = modifiers;
        _correctionThresholdUnits = correctionThresholdUnits;
        _correctionDurationMilliseconds = correctionDurationMilliseconds;
        AuthoritativePosition = start;
        Position = start;
    }

    /// <summary>Gets the local entity.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the last server position.</summary>
    public Position AuthoritativePosition { get; private set; }

    /// <summary>Gets the predicted position.</summary>
    public Position Position { get; private set; }

    /// <summary>Gets the newest input the server processed.</summary>
    public uint LastAckedSequence { get; private set; }

    /// <summary>Gets the inputs the server has not confirmed.</summary>
    public IReadOnlyList<PendingCommand> Unacked => _unacked;

    /// <summary>Gets the correction being smoothed, if any.</summary>
    public PredictionCorrection? Correction { get; private set; }

    /// <summary>Gets where to draw the character.</summary>
    /// <remarks>
    /// A correction stores the offset between the picture and the predicted position when it started.
    /// The predicted position keeps moving as new inputs are applied, so the remaining offset is added to
    /// the current prediction instead of freezing the character at the position the correction began from.
    /// </remarks>
    public WorldPosition RenderWorldPosition
    {
        get
        {
            if (Correction is null)
            {
                return Position.World;
            }

            var resolved = Correction.Resolve();
            return Position.World.Translate(resolved.X - Correction.To.X, resolved.Y - Correction.To.Y);
        }
    }

    /// <summary>Applies one tick's input at once and remembers it until the server confirms it.</summary>
    /// <param name="command">The input; only moves change the position.</param>
    /// <returns><see langword="false"/> when the server already passed this sequence.</returns>
    public bool Predict(in PendingCommand command)
    {
        if (command.Sequence == 0)
        {
            throw new ArgumentException("A pending command needs a non-zero sequence.", nameof(command));
        }

        if (LastAckedSequence != 0 && !IsNewer(command.Sequence, LastAckedSequence))
        {
            return false;
        }

        if (command.Kind != ClientCommandKind.Move)
        {
            return true;
        }

        if (_unacked.Count == MaxUnacked)
        {
            _unacked.RemoveAt(0);
        }

        _unacked.Add(command);
        Position = Apply(Position, command);
        return true;
    }

    /// <summary>Restarts from a server position and replays what the server has not processed.</summary>
    /// <param name="authoritative">The server position.</param>
    /// <param name="ackInputSequence">The last move input the server processed.</param>
    public PredictionReconcileResult Reconcile(in Position authoritative, uint ackInputSequence)
    {
        if (ackInputSequence != 0 && (LastAckedSequence == 0 || IsNewer(ackInputSequence, LastAckedSequence)))
        {
            LastAckedSequence = ackInputSequence;
        }

        var dropped = _unacked.RemoveAll(command =>
            LastAckedSequence != 0 && !IsNewer(command.Sequence, LastAckedSequence)
        );

        AuthoritativePosition = authoritative;
        var (delta, started) = Replay();
        return new PredictionReconcileResult(dropped, _unacked.Count, started, delta);
    }

    /// <summary>Removes an input the server refused and replays the rest.</summary>
    /// <param name="sequence">The refused input.</param>
    public bool Reject(uint sequence)
    {
        if (_unacked.RemoveAll(command => command.Sequence == sequence) == 0)
        {
            return false;
        }

        Replay();
        return true;
    }

    /// <summary>Removes the input a rejection event names.</summary>
    /// <param name="rejected">The rejection.</param>
    public bool ApplyRejection(in CommandRejectedEvent rejected) => Reject(rejected.Sequence);

    /// <summary>Advances the correction smoothing.</summary>
    /// <param name="elapsedMilliseconds">The time since the last frame.</param>
    /// <returns><see langword="true"/> when a correction finished.</returns>
    public bool AdvanceVisual(int elapsedMilliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(elapsedMilliseconds);

        if (Correction is null || !Correction.Advance(elapsedMilliseconds))
        {
            return false;
        }

        Correction = null;
        return true;
    }

    /// <summary>Forgets every input and snaps to a server position.</summary>
    /// <param name="authoritative">The server position.</param>
    public void Reset(in Position authoritative)
    {
        _unacked.Clear();
        AuthoritativePosition = authoritative;
        Position = authoritative;
        Correction = null;
        LastAckedSequence = 0;
    }

    private (long DeltaSquared, bool Started) Replay()
    {
        var before = RenderWorldPosition;
        var previous = Position.World;
        var position = AuthoritativePosition;
        foreach (var command in _unacked)
        {
            position = Apply(position, command);
        }

        Position = position;

        // A reconciliation that reproduces the prediction introduces no new disagreement. An active
        // correction keeps decaying on top of the moving prediction instead of restarting every snapshot.
        if (position.World == previous)
        {
            return (0, false);
        }

        var delta = before.DistanceSquared(position.World);
        if (delta == 0)
        {
            Correction = null;
            return (0, false);
        }

        var threshold = (long)_correctionThresholdUnits * _correctionThresholdUnits;
        if (delta <= threshold)
        {
            Correction = new PredictionCorrection(before, position.World, _correctionDurationMilliseconds);
            return (delta, true);
        }

        // A disagreement larger than the smoothing range is a real teleport or wall correction: the
        // picture snaps to the new position at once rather than sliding there.
        Correction = null;
        return (delta, false);
    }

    private Position Apply(in Position origin, in PendingCommand command)
    {
        var modifiers = _modifiers?.Invoke() ?? default;
        if (command.Heading == 0 || modifiers.CannotMove || _walls is EventWalls { Held: true })
        {
            return origin;
        }

        return WalkStep.Move(
            _walls,
            origin,
            new Heading(command.Heading),
            WalkStep.Speed(_rules, command.Mode, modifiers),
            modifiers
        );
    }

    private static bool IsNewer(uint candidate, uint reference) => unchecked((int)(candidate - reference)) > 0;
}
