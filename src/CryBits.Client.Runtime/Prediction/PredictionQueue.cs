using CryBits.Client.Runtime.Input;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Steps;
using System.Collections.Immutable;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Client.Runtime.Prediction;

/// <summary>
/// Client-side prediction and reconciliation for the local player.
/// </summary>
/// <remarks>
/// <para>
/// Every generated command is applied locally the instant it is produced, through the same integer
/// <see cref="MovementKernel"/> the server runs. The command is also kept in an unacknowledged queue,
/// so the client can reproduce its own state from any authoritative position the server confirms.
/// </para>
/// <para>
/// One move command is one completed tile step. The kernel is still asked to integrate the step, because
/// it owns collision, speed, and arrival; the queue simply advances until the step lands. That makes the
/// replay contract exact: replaying the unacknowledged commands from the authoritative position
/// reproduces the predicted state byte for byte, so a reconciliation can never drift.
/// </para>
/// <para>
/// On a snapshot the queue retires every command the acknowledgement covers, resets the predicted state
/// to the authoritative placement, and replays the rest. The predicted state is therefore always the
/// server state plus the in-flight commands, never an accumulation of guesses. When the correction is
/// larger than the threshold, the difference is smoothed visually for a short duration; the smoothing
/// touches only what is drawn and never what is simulated or sent.
/// </para>
/// <para>
/// A rejected command is removed and the remainder is replayed from the last authoritative state, so a
/// refused step stops moving the character immediately instead of waiting for the next snapshot. There is
/// no wall clock anywhere: time enters only as a caller-supplied frame delta for the visual correction.
/// </para>
/// </remarks>
public sealed class PredictionQueue
{
    /// <summary>The default visual-correction threshold, in world units (half a tile).</summary>
    public const int DefaultCorrectionThresholdUnits = WorldUnits.PerTile / 2;

    /// <summary>The default visual-correction duration, in milliseconds.</summary>
    public const int DefaultCorrectionDurationMilliseconds = 150;

    private const int MaxTicksPerStep = WorldUnits.PerTile + WorldUnits.PerTile;

    private readonly EntityHandle _actor;
    private readonly IMapCollision _collision;
    private readonly MovementRules _rules;
    private readonly List<PendingCommand> _unacked = [];
    private readonly int _correctionThresholdUnits;
    private readonly int _correctionDurationMilliseconds;

    private Position _authoritative;
    private Position _position;
    private MovementComponent _movement;
    private PredictionCorrection? _correction;
    private uint _lastAckedSequence;

    /// <summary>Creates a prediction queue.</summary>
    /// <param name="actor">The local player handle; must not be <see cref="EntityHandle.None"/>.</param>
    /// <param name="start">The authoritative spawn placement; it names the map the player is on.</param>
    /// <param name="collision">The collision view the kernel queries.</param>
    /// <param name="rules">The movement tunables.</param>
    /// <param name="correctionThresholdUnits">
    /// The world-unit delta above which a correction is smoothed rather than snapped.
    /// </param>
    /// <param name="correctionDurationMilliseconds">How long a smoothed correction takes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collision"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="actor"/> is <see cref="EntityHandle.None"/> or a tuning value is negative.
    /// </exception>
    public PredictionQueue(
        EntityHandle actor,
        in Position start,
        IMapCollision collision,
        in MovementRules rules,
        int correctionThresholdUnits = DefaultCorrectionThresholdUnits,
        int correctionDurationMilliseconds = DefaultCorrectionDurationMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(collision);
        ArgumentOutOfRangeException.ThrowIfNegative(correctionThresholdUnits);
        ArgumentOutOfRangeException.ThrowIfNegative(correctionDurationMilliseconds);

        if (actor.IsNone)
        {
            throw new ArgumentOutOfRangeException(nameof(actor), actor, "Prediction needs a real actor.");
        }

        _actor = actor;
        _collision = collision;
        _rules = rules;
        _correctionThresholdUnits = correctionThresholdUnits;
        _correctionDurationMilliseconds = correctionDurationMilliseconds;

        _authoritative = start;
        _position = start;
        _movement = PredictedPlayerState.At(start).Movement;
    }

    /// <summary>The local player handle.</summary>
    public EntityHandle Actor => _actor;

    /// <summary>The authoritative placement the last reconciliation confirmed.</summary>
    public Position AuthoritativePosition => _authoritative;

    /// <summary>The predicted placement to draw.</summary>
    public Position Position => _position;

    /// <summary>The predicted in-flight movement.</summary>
    public MovementComponent Movement => _movement;

    /// <summary>The highest acknowledged client sequence.</summary>
    public uint LastAckedSequence => _lastAckedSequence;

    /// <summary>The commands still awaiting acknowledgement, in sequence order.</summary>
    public IReadOnlyList<PendingCommand> Unacked => _unacked;

    /// <summary>The number of commands still awaiting acknowledgement.</summary>
    public int UnackedCount => _unacked.Count;

    /// <summary>The active visual correction, or <see langword="null"/> when the position is exact.</summary>
    public PredictionCorrection? Correction => _correction;

    /// <summary>The world position to draw this frame.</summary>
    /// <remarks>
    /// While a correction is active this is the smoothed position; otherwise it is the predicted
    /// position. A renderer must use this value, not <see cref="Position"/>, so the local player never
    /// visibly snaps.
    /// </remarks>
    public WorldPosition RenderWorldPosition => _correction?.Resolve() ?? _position.World;

    /// <summary>Records one generated command and predicts its effect immediately.</summary>
    /// <param name="command">The command the input layer generated.</param>
    /// <returns><see langword="false"/> when the sequence was already acknowledged and is ignored.</returns>
    /// <exception cref="ArgumentException">The command sequence is zero.</exception>
    /// <remarks>
    /// Only a move command changes the predicted state. Attack and use commands have no local effect the
    /// client is allowed to simulate, so they are queued and retired by the acknowledgement alone.
    /// </remarks>
    public bool Enqueue(in PendingCommand command)
    {
        if (command.Sequence == 0)
        {
            throw new ArgumentException("A pending command needs a non-zero sequence.", nameof(command));
        }

        if (_lastAckedSequence != 0 && !IsNewer(command.Sequence, _lastAckedSequence))
        {
            return false;
        }

        _unacked.Add(command);

        if (command.Kind == ClientCommandKind.Move)
        {
            ApplyMove(command);
        }

        return true;
    }

    /// <summary>Reconciles the prediction with an authoritative snapshot.</summary>
    /// <param name="authoritative">The authoritative placement the server confirmed.</param>
    /// <param name="ackInputSequence">The last client sequence the server processed.</param>
    /// <returns>What the reconciliation dropped, replayed, and smoothed.</returns>
    /// <remarks>
    /// The acknowledgement retires commands in order, so a stale ack (an older snapshot arriving late)
    /// simply retires fewer commands and replays more; it can never un-retire a command or move the
    /// prediction backwards past the authoritative state.
    /// </remarks>
    public PredictionReconcileResult Reconcile(in Position authoritative, uint ackInputSequence)
    {
        WorldPosition before = RenderWorldPosition;

        _authoritative = authoritative;
        if (ackInputSequence != 0 && IsNewer(ackInputSequence, _lastAckedSequence))
        {
            _lastAckedSequence = ackInputSequence;
        }

        var dropped = 0;
        while (dropped < _unacked.Count
            && _lastAckedSequence != 0
            && !IsNewer(_unacked[dropped].Sequence, _lastAckedSequence))
        {
            dropped++;
        }

        if (dropped != 0)
        {
            _unacked.RemoveRange(0, dropped);
        }

        _position = authoritative;
        _movement = PredictedPlayerState.At(authoritative).Movement;
        var replayed = Replay();

        long deltaSquared = DistanceSquared(before, _position.World);
        bool started = StartCorrection(before, deltaSquared, force: false);

        return new PredictionReconcileResult(dropped, replayed, started, deltaSquared);
    }

    /// <summary>Removes a rejected command and forces a replay correction.</summary>
    /// <param name="sequence">The rejected client sequence.</param>
    /// <returns><see langword="true"/> when a command was removed.</returns>
    /// <remarks>
    /// The rejected command is dropped rather than kept: the server has already decided it did not
    /// happen, so replaying it would keep the character walking into the rejection. The remaining
    /// commands are replayed from the last authoritative state, and the visual delta is always smoothed
    /// even when it is small, because the player must see that the input was refused.
    /// </remarks>
    public bool Reject(uint sequence)
    {
        var index = -1;
        for (var candidate = 0; candidate < _unacked.Count; candidate++)
        {
            if (_unacked[candidate].Sequence == sequence)
            {
                index = candidate;
                break;
            }
        }

        if (index < 0)
        {
            return false;
        }

        WorldPosition before = RenderWorldPosition;
        _unacked.RemoveAt(index);

        _position = _authoritative;
        _movement = PredictedPlayerState.At(_authoritative).Movement;
        Replay();

        StartCorrection(before, DistanceSquared(before, _position.World), force: true);
        return true;
    }

    /// <summary>Applies a rejection event from the server.</summary>
    /// <param name="rejected">The rejection event.</param>
    /// <returns><see langword="true"/> when the rejected command was still pending.</returns>
    /// <remarks>
    /// A rejection for a command that was already acknowledged is stale, and ignoring it is correct:
    /// the command's effect is already part of the authoritative state.
    /// </remarks>
    public bool ApplyRejection(in CommandRejectedEvent rejected) => Reject(rejected.Sequence);

    /// <summary>Advances the visual correction by the elapsed frame time.</summary>
    /// <param name="elapsedMilliseconds">The frame delta in milliseconds; must not be negative.</param>
    /// <returns><see langword="true"/> when a correction completed and was dropped.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="elapsedMilliseconds"/> is negative.</exception>
    public bool AdvanceVisual(int elapsedMilliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(elapsedMilliseconds);

        if (_correction is null || !_correction.Advance(elapsedMilliseconds))
        {
            return false;
        }

        _correction = null;
        return true;
    }

    /// <summary>Restarts prediction from an authoritative placement.</summary>
    /// <param name="authoritative">The placement to rest on.</param>
    /// <remarks>
    /// Called on a reconnect and on a zone change. The command sequence belongs to the generator, which
    /// resets alongside this queue, so the queue only forgets the acknowledgement and the pending work.
    /// </remarks>
    public void Reset(in Position authoritative)
    {
        _unacked.Clear();
        _authoritative = authoritative;
        _position = authoritative;
        _movement = PredictedPlayerState.At(authoritative).Movement;
        _correction = null;
        _lastAckedSequence = 0;
    }

    /// <summary>Replays every unacknowledged move command.</summary>
    /// <returns>The number of commands replayed.</returns>
    private int Replay()
    {
        var replayed = 0;
        for (var index = 0; index < _unacked.Count; index++)
        {
            if (_unacked[index].Kind == ClientCommandKind.Move)
            {
                ApplyMove(_unacked[index]);
                replayed++;
            }
        }

        return replayed;
    }

    /// <summary>Runs one command through the kernel to completion.</summary>
    /// <param name="command">The move command to apply.</param>
    private void ApplyMove(in PendingCommand command)
    {
        MovementStartResult start = MovementKernel.Start(
            _position,
            _movement,
            command.Direction,
            command.Mode,
            _collision,
            _rules);

        if (!start.Started)
        {
            // A blocked or invalid step is a no-op locally, exactly as it is on the server. The server
            // still decides whether to reject the command; prediction only refuses to invent movement.
            return;
        }

        _position = start.Position;
        _movement = start.Movement;

        var ticks = 0;
        while (_movement.Moving)
        {
            MovementStepResult step = MovementKernel.Advance(_position, _movement, _rules);
            _position = step.Position;
            _movement = step.Movement;

            if (++ticks > MaxTicksPerStep)
            {
                throw new InvalidOperationException(
                    "The movement kernel did not complete a tile step within its tick bound.");
            }
        }

    }

    private bool StartCorrection(WorldPosition from, long deltaSquaredUnits, bool force)
    {
        long thresholdSquared = (long)_correctionThresholdUnits * _correctionThresholdUnits;
        bool required = force || deltaSquaredUnits > thresholdSquared;
        if (!required)
        {
            _correction = null;
            return false;
        }

        _correction = deltaSquaredUnits == 0
            ? null
            : new PredictionCorrection(from, _position.World, _correctionDurationMilliseconds);

        return _correction is not null;
    }

    private static long DistanceSquared(WorldPosition from, WorldPosition to) => from.DistanceSquared(to);

    private static bool IsNewer(uint candidate, uint reference)
    {
        return unchecked((int)(candidate - reference)) > 0;
    }
}
