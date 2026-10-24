using CryBits.Client.Runtime.Input;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Steps;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Client.Runtime.Prediction;

/// <summary>
/// Client-side prediction and reconciliation for the local player, integrated per tick.
/// </summary>
/// <remarks>
/// <para>
/// A move command is a one-tile intent, not a teleport (ADR-040). The client stores the local player as a
/// <c>(Position, Movement)</c> pair and integrates the in-flight step with
/// <c>MovementKernel.Advance</c> exactly once per authoritative tick, which is the same rule the
/// zone runs. <see cref="Enqueue"/> therefore records a command; it never completes a step.
/// </para>
/// <para>
/// A tick advances the in-flight step first and only then starts the next pending move command when the
/// player is idle. That is the simulation's intra-tick order (ADR-040a): a command accepted in tick T
/// first integrates in tick T+1, so a fresh tile traversal takes
/// <c>ceil(tileUnits / speed) + 1</c> ticks. Mirroring the order is what keeps client and server
/// positions identical; starting before advancing would put the client one tick ahead for the whole
/// session. Because commands start one per tick at most, the predicted lead over the server can never
/// exceed one in-flight step, however far ahead the input runs.
/// </para>
/// <para>
/// Reconciliation resets the pair to the authoritative <c>(Position, Movement)</c> the snapshot carries
/// for the acknowledgement, then re-runs the same number of ticks the client advanced since the previous
/// reconciliation. The counter restarts after the replay, so the client resumes at "now" on a corrected
/// state instead of collapsing its lead and rubber-banding on every snapshot.
/// </para>
/// <para>
/// A rejected command is removed and the interval is replayed without it, which stops the character
/// immediately. Corrections are purely visual: the smoothing affects the drawn world position, never the
/// predicted state and never a command. Time enters only as caller-supplied ticks and frame milliseconds;
/// there is no wall clock.
/// </para>
/// </remarks>
public sealed class PredictionQueue
{
    /// <summary>The default visual-correction threshold, in world units (half a tile).</summary>
    public const int DefaultCorrectionThresholdUnits = WorldUnits.PerTile / 2;

    /// <summary>The default visual-correction duration, in milliseconds.</summary>
    public const int DefaultCorrectionDurationMilliseconds = 150;

    /// <summary>The maximum number of ticks one reconciliation replays.</summary>
    /// <remarks>
    /// A client that has run for a long time without a snapshot has no useful prediction to reproduce, and
    /// an unbounded replay would let a stalled stream stall the frame. Ten seconds at 60 ticks is far
    /// beyond any survivable gap; past it the authoritative state is adopted as it is.
    /// </remarks>
    public const int MaxReplayTicks = 600;

    private readonly EntityHandle _actor;
    private readonly IMapCollision _collision;
    private readonly MovementRules _rules;
    private readonly List<PendingCommand> _unacked = [];
    private readonly int _correctionThresholdUnits;
    private readonly int _correctionDurationMilliseconds;

    private Position _authoritative;
    private MovementComponent _authoritativeMovement;
    private Position _position;
    private MovementComponent _movement;
    private PredictionCorrection? _correction;
    private uint _lastAckedSequence;
    private int _nextCommand;
    private int _ticksSinceAuthority;

    /// <summary>Creates a prediction queue.</summary>
    /// <param name="actor">The local player handle; must not be <see cref="EntityHandle.None"/>.</param>
    /// <param name="start">The authoritative spawn placement; it names the map the player is on.</param>
    /// <param name="collision">The collision view the kernel queries.</param>
    /// <param name="rules">The movement tunables, which supply the speed the snapshot omits.</param>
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
        _authoritativeMovement = PredictedPlayerState.At(start).Movement;
        _position = start;
        _movement = _authoritativeMovement;
    }

    /// <summary>The local player handle.</summary>
    public EntityHandle Actor => _actor;

    /// <summary>The authoritative placement the last reconciliation confirmed.</summary>
    public Position AuthoritativePosition => _authoritative;

    /// <summary>The predicted placement.</summary>
    public Position Position => _position;

    /// <summary>The predicted in-flight movement.</summary>
    public MovementComponent Movement => _movement;

    /// <summary>The highest acknowledged client sequence.</summary>
    public uint LastAckedSequence => _lastAckedSequence;

    /// <summary>The commands still awaiting acknowledgement, in sequence order.</summary>
    public IReadOnlyList<PendingCommand> Unacked => _unacked;

    /// <summary>The number of commands still awaiting acknowledgement.</summary>
    public int UnackedCount => _unacked.Count;

    /// <summary>The number of pending move commands that have not been started yet.</summary>
    public int PendingMoveCommands
    {
        get
        {
            var pending = 0;
            for (var index = _nextCommand; index < _unacked.Count; index++)
            {
                if (_unacked[index].Kind == ClientCommandKind.Move)
                {
                    pending++;
                }
            }

            return pending;
        }
    }

    /// <summary>The number of ticks advanced since the last reconciliation.</summary>
    public int TicksSinceAuthority => _ticksSinceAuthority;

    /// <summary>The active visual correction, or <see langword="null"/> when the position is exact.</summary>
    public PredictionCorrection? Correction => _correction;

    /// <summary>The world position to draw this frame.</summary>
    /// <remarks>
    /// While a correction is active this is the smoothed position; otherwise it is the predicted
    /// position. A renderer must use this value, not <see cref="Position"/>, so the local player never
    /// visibly snaps.
    /// </remarks>
    public WorldPosition RenderWorldPosition => _correction?.Resolve() ?? _position.World;

    /// <summary>Records one generated command without moving the character.</summary>
    /// <param name="command">The command the input layer generated.</param>
    /// <returns><see langword="false"/> when the sequence was already acknowledged and is ignored.</returns>
    /// <exception cref="ArgumentException">The command sequence is zero.</exception>
    /// <remarks>
    /// A recorded move command starts at the end of the next <see cref="AdvanceTick"/>, after the
    /// in-flight step has advanced, so it first integrates on the tick after that (ADR-040a). Attack and
    /// use commands have no local effect the client may simulate, so they are queued only to be retired
    /// by the acknowledgement.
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
        return true;
    }

    /// <summary>Advances the local simulation by exactly one authoritative tick.</summary>
    /// <remarks>
    /// The host calls this once per simulation tick, at the same fixed rate as the server. It is never
    /// called from a render frame and never more than once per tick.
    /// </remarks>
    public void AdvanceTick()
    {
        AdvanceOneTick(out _);
        _ticksSinceAuthority++;
    }

    /// <summary>Reconciles the prediction with an authoritative snapshot.</summary>
    /// <param name="authoritative">The authoritative placement at the acknowledgement.</param>
    /// <param name="authoritativeMovement">
    /// The authoritative in-flight movement at the acknowledgement, or <see langword="null"/> when the
    /// entity is idle or the component was not replicated.
    /// </param>
    /// <param name="ackInputSequence">The last client sequence the server processed.</param>
    /// <returns>What the reconciliation dropped, replayed, and smoothed.</returns>
    /// <remarks>
    /// <para>
    /// The acknowledgement retires commands in order, so a stale acknowledgement retires fewer commands
    /// and replays more; it can never un-retire a command or move the prediction backwards past the
    /// authoritative state.
    /// </para>
    /// <para>
    /// The replay length is the number of ticks this queue advanced since the previous reconciliation,
    /// not a difference between snapshot ticks. That is exact under the fixed snapshot cadence the
    /// runtime promises: the server builds one snapshot per interval and the client applies it at the
    /// start of the next interval, so the snapshot describes the state that interval began from.
    /// <see cref="CryBits.Protocol.Snapshots.SnapshotHeader.ServerTick"/> is deliberately not an input:
    /// a tick difference cannot reveal how stale a snapshot is without a clock the client does not own,
    /// and deriving the count from it would change the replay length when the cadence changes. A host
    /// that changes the cadence must change how many ticks it advances between reconciliations, not the
    /// header. A snapshot that arrives with zero elapsed ticks replays nothing and simply adopts the
    /// authoritative state.
    /// </para>
    /// </remarks>
    public PredictionReconcileResult Reconcile(
        in Position authoritative,
        MovementView? authoritativeMovement,
        uint ackInputSequence)
    {
        WorldPosition before = RenderWorldPosition;
        int ticks = Math.Min(_ticksSinceAuthority, MaxReplayTicks);

        _authoritative = authoritative;
        _authoritativeMovement = SeedMovement(authoritative, authoritativeMovement);

        if (ackInputSequence != 0 && IsNewer(ackInputSequence, _lastAckedSequence))
        {
            _lastAckedSequence = ackInputSequence;
        }

        int dropped = DropAcknowledged();

        _position = authoritative;
        _movement = _authoritativeMovement;
        _nextCommand = 0;

        var replayed = 0;
        for (var tick = 0; tick < ticks; tick++)
        {
            AdvanceOneTick(out bool started);
            if (started)
            {
                replayed++;
            }
        }

        _ticksSinceAuthority = 0;

        long deltaSquared = DistanceSquared(before, _position.World);
        bool startedCorrection = StartCorrection(before, deltaSquared, force: false);

        return new PredictionReconcileResult(dropped, replayed, startedCorrection, deltaSquared);
    }

    /// <summary>Removes a rejected command and forces a replay correction.</summary>
    /// <param name="sequence">The rejected client sequence.</param>
    /// <returns><see langword="true"/> when a command was removed.</returns>
    /// <remarks>
    /// The rejected command is dropped rather than kept: the server has already decided it did not
    /// happen, so replaying it would keep the character walking into the rejection. The interval since the
    /// last acknowledgement is replayed without it, and the visual delta is always smoothed even when it is
    /// small, because the player must see that the input was refused.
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
        _movement = _authoritativeMovement;
        _nextCommand = 0;

        int ticks = Math.Min(_ticksSinceAuthority, MaxReplayTicks);
        for (var tick = 0; tick < ticks; tick++)
        {
            AdvanceOneTick(out _);
        }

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
    /// <param name="movement">The in-flight movement to resume, or <see langword="null"/> when idle.</param>
    /// <remarks>
    /// Called on a reconnect and on a zone change. The command sequence belongs to the generator, which
    /// resets alongside this queue, so the queue only forgets the acknowledgement and the pending work.
    /// </remarks>
    public void Reset(in Position authoritative, MovementView? movement = null)
    {
        _unacked.Clear();
        _authoritative = authoritative;
        _authoritativeMovement = SeedMovement(authoritative, movement);
        _position = authoritative;
        _movement = _authoritativeMovement;
        _correction = null;
        _lastAckedSequence = 0;
        _nextCommand = 0;
        _ticksSinceAuthority = 0;
    }

    /// <summary>Runs one tick: advance the in-flight step, then start at most one pending command.</summary>
    /// <param name="startedCommand">Whether the tick started a move command.</param>
    /// <remarks>
    /// This is the simulation's order, not the input's: a command is accepted for the tick but begins
    /// integrating on the next one (ADR-040a). The step that completed on this tick is committed before
    /// the next command starts, so the client never starts a command from a stale in-flight state.
    /// </remarks>
    private void AdvanceOneTick(out bool startedCommand)
    {
        startedCommand = false;

        MovementStepResult step = MovementKernel.Advance(_position, _movement, _rules);
        _position = step.Position;
        _movement = step.Movement;

        if (!_movement.Moving)
        {
            startedCommand = StartNextCommand();
        }
    }

    /// <summary>Starts the next pending move command, which is one tile intent.</summary>
    /// <returns><see langword="true"/> when a step was committed.</returns>
    private bool StartNextCommand()
    {
        while (_nextCommand < _unacked.Count)
        {
            PendingCommand command = _unacked[_nextCommand];
            _nextCommand++;

            if (command.Kind != ClientCommandKind.Move)
            {
                continue;
            }

            // A blocked or invalid step consumes the command for this tick without inventing movement.
            // The server still decides whether to reject it, and a rejection removes it from the queue.
            MovementStartResult start = MovementKernel.Start(
                _position,
                _movement,
                command.Direction,
                command.Mode,
                _collision,
                _rules);

            if (start.Started)
            {
                _position = start.Position;
                _movement = start.Movement;
                return true;
            }

            return false;
        }

        return false;
    }

    /// <summary>Drops the commands the acknowledgement covers.</summary>
    /// <returns>The number of commands dropped.</returns>
    private int DropAcknowledged()
    {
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

        return dropped;
    }

    /// <summary>Rebuilds the in-flight movement component from a replicated view.</summary>
    /// <param name="authoritative">The authoritative placement.</param>
    /// <param name="movement">The replicated movement view, or <see langword="null"/>.</param>
    /// <returns>The movement component to seed prediction with.</returns>
    /// <remarks>
    /// The snapshot omits the destination and the speed, so they are derived exactly as ADR-040 says: the
    /// destination is the tile plus the direction, and the speed comes from the rules for the replicated
    /// pace. An inconsistent or non-cardinal view seeds an idle step rather than inventing one.
    /// </remarks>
    private MovementComponent SeedMovement(in Position authoritative, MovementView? movement)
    {
        if (movement is not { Moving: true } view
            || !view.Direction.IsCardinal()
            || view.Target == authoritative.World)
        {
            return PredictedPlayerState.At(authoritative).Movement;
        }

        int speed = view.Pace == MovementPace.Run
            ? _rules.RunUnitsPerTick
            : _rules.WalkUnitsPerTick;

        if (speed <= 0)
        {
            return PredictedPlayerState.At(authoritative).Movement;
        }

        MovementMode mode = view.Pace == MovementPace.Run ? MovementMode.Run : MovementMode.Walk;
        TilePosition destination = authoritative.Tile + view.Direction.Delta();

        return new MovementComponent(
            view.Target,
            destination,
            view.Direction,
            mode,
            speed,
            Moving: true);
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
