using CryBits.Client.Runtime.Diagnostics;
using CryBits.Client.Runtime.Input;
using CryBits.Client.Runtime.Prediction;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Presentation.Views;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Movement.Collision;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Client.Tests.Prediction;

/// <summary>Per-tick prediction, replay, reconciliation, and visual correction.</summary>
public sealed class PredictionQueueTests
{
    private static readonly EntityHandle Actor = new(1, 1);
    private static readonly MapId Map = new(Guid.Parse("55555555-5555-4555-8555-555555555555"));
    private static readonly MovementRules Rules = new(
        walkUnitsPerTick: 256,
        runUnitsPerTick: 512,
        diagonalCostNumerator: 2,
        diagonalCostDenominator: 2);

    /// <summary>The world units a walk step covers per tick.</summary>
    private const int WalkPerTick = 256;

    [Fact]
    public void Enqueue_RecordsTheCommandWithoutMovingTheCharacter()
    {
        PredictionQueue queue = CreateQueue(out _);

        Assert.True(queue.Enqueue(Move(1, Direction.Right)));

        Assert.Equal(Start(), queue.Position);
        Assert.False(queue.Movement.Moving);
        Assert.Equal(1, queue.UnackedCount);
        Assert.Equal(1, queue.PendingMoveCommands);
    }

    [Fact]
    public void AdvanceTick_StartsTheCommandAndFirstIntegratesOnTheNextTick()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));

        // ADR-040a: the tick advances the in-flight step, then starts at most one command. A command
        // accepted now begins integrating on the next tick.
        queue.AdvanceTick();

        Assert.Equal(Start(), queue.Position);
        Assert.True(queue.Movement.Moving);
        Assert.Equal(1, queue.TicksSinceAuthority);

        queue.AdvanceTick();

        Assert.Equal(Start().World.Translate(WalkPerTick, 0), queue.Position.World);
        Assert.Equal(TilePosition.Zero, queue.Position.Tile);
        Assert.True(queue.Movement.Moving);
        Assert.Equal(2, queue.TicksSinceAuthority);
    }

    [Fact]
    public void AdvanceTick_IntegratesTheStepOverSeveralTicksAndLandsExactly()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));

        // One tick starts the step and four ticks integrate a 1024-unit tile at 256 units per tick.
        for (var tick = 0; tick < 5; tick++)
        {
            queue.AdvanceTick();
        }

        Assert.Equal(new TilePosition(1, 0), queue.Position.Tile);
        Assert.Equal(new WorldPosition((1024) + 512, 512), queue.Position.World);
        Assert.False(queue.Movement.Moving);
        Assert.Equal(Direction.Right, queue.Position.Facing);
    }

    [Fact]
    public void AdvanceTick_StartsAtMostOneCommandPerTick()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));
        queue.Enqueue(Move(2, Direction.Right));
        queue.Enqueue(Move(3, Direction.Right));

        // Four ticks: the first starts the step, the next three integrate it part-way.
        for (var tick = 0; tick < 4; tick++)
        {
            queue.AdvanceTick();
        }

        Assert.Equal(TilePosition.Zero, queue.Position.Tile);
        Assert.True(queue.Movement.Moving);
        Assert.Equal(2, queue.PendingMoveCommands);

        // The arrival tick commits the step and starts the second command; it first integrates next tick.
        queue.AdvanceTick();

        Assert.Equal(new TilePosition(1, 0), queue.Position.Tile);
        Assert.True(queue.Movement.Moving);
        Assert.Equal(1, queue.PendingMoveCommands);

        queue.AdvanceTick();
        Assert.Equal(new WorldPosition((1024) + 512 + WalkPerTick, 512), queue.Position.World);
    }

    [Fact]
    public void Enqueue_IsIgnoredOnceTheSequenceWasAcknowledged()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));
        queue.AdvanceTick();
        queue.Reconcile(queue.Position, null, ackInputSequence: 1);

        Assert.False(queue.Enqueue(Move(1, Direction.Left)));
    }

    [Fact]
    public void Reconcile_DropsAcknowledgedCommandsAndReplaysTheInterval()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));
        queue.Enqueue(Move(2, Direction.Right));
        queue.Enqueue(Move(3, Direction.Right));

        queue.AdvanceTick();
        queue.AdvanceTick();

        PredictionReconcileResult result = queue.Reconcile(Start(), null, ackInputSequence: 1);

        // Two ticks elapsed locally; the replay re-runs them from the authoritative placement using the
        // commands the server has not acknowledged.
        Assert.Equal(1, result.DroppedCommands);
        Assert.Equal(1, result.ReplayedCommands);
        Assert.Equal(2, queue.UnackedCount);
        Assert.Equal(1u, queue.LastAckedSequence);
        Assert.Equal(Start().World.Translate(1 * WalkPerTick, 0), queue.Position.World);
        Assert.Equal(0, queue.TicksSinceAuthority);
    }

    [Fact]
    public void Reconcile_FromAMidStepAuthoritativePosition_ContinuesTheStep()
    {
        PredictionQueue queue = CreateQueue(out _);

        var midStep = new Position(
            Map,
            TilePosition.Zero,
            new WorldPosition(512 + 512, 512),
            Direction.Right);

        var inFlight = new MovementView(
            new WorldPosition((1024) + 512, 512),
            Direction.Right,
            MovementPace.Walk,
            Moving: true);

        queue.Reconcile(midStep, inFlight, ackInputSequence: 0);

        Assert.True(queue.Movement.Moving);
        Assert.Equal(new WorldPosition(1536, 512), queue.Movement.Target);
        Assert.Equal(new TilePosition(1, 0), queue.Movement.Destination);

        queue.AdvanceTick();
        Assert.Equal(new WorldPosition(1280, 512), queue.Position.World);

        queue.AdvanceTick();
        Assert.Equal(new TilePosition(1, 0), queue.Position.Tile);
        Assert.False(queue.Movement.Moving);
    }

    [Fact]
    public void Reconcile_ServerCorrection_ReplaysFromTheAuthoritativePosition()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));
        queue.Enqueue(Move(2, Direction.Down));
        queue.AdvanceTick();

        var authoritative = new Position(
            Map,
            new TilePosition(4, 4),
            new WorldPosition((4 * 1024) + 512, (4 * 1024) + 512),
            Direction.Right);

        PredictionReconcileResult result = queue.Reconcile(authoritative, null, ackInputSequence: 1);

        Assert.Equal(1, result.DroppedCommands);
        Assert.Equal(1, result.ReplayedCommands);
        Assert.Equal(authoritative.Map, queue.Position.Map);
        Assert.Equal(new TilePosition(4, 5), queue.Movement.Destination);
    }

    [Fact]
    public void Reconcile_ALargeCorrection_IsSmoothedVisually()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));
        queue.AdvanceTick();
        queue.AdvanceTick();

        var authoritative = new Position(
            Map,
            new TilePosition(20, 20),
            new WorldPosition((20 * 1024) + 512, (20 * 1024) + 512),
            Direction.Right);

        PredictionReconcileResult result = queue.Reconcile(authoritative, null, ackInputSequence: 1);

        Assert.True(result.CorrectionStarted);
        Assert.NotNull(queue.Correction);
        Assert.Equal(authoritative.World, queue.Position.World);

        WorldPosition atStart = queue.RenderWorldPosition;
        queue.AdvanceVisual(75);
        WorldPosition midway = queue.RenderWorldPosition;

        Assert.Equal(512 + WalkPerTick, atStart.X);
        Assert.True(midway.X > atStart.X);
        Assert.True(midway.X < authoritative.World.X);

        Assert.True(queue.AdvanceVisual(75));
        Assert.Null(queue.Correction);
        Assert.Equal(authoritative.World, queue.RenderWorldPosition);
    }

    [Fact]
    public void Reconcile_ASmallCorrection_Snaps()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Reconcile(Start(), null, ackInputSequence: 1);

        var authoritative = Start() with { World = Start().World.Translate(16, 0) };
        PredictionReconcileResult result = queue.Reconcile(authoritative, null, ackInputSequence: 1);

        Assert.False(result.CorrectionStarted);
        Assert.Null(queue.Correction);
        Assert.Equal(authoritative.World, queue.RenderWorldPosition);
    }

    [Fact]
    public void Reconcile_WithAnInconsistentMovementView_SeedsIdleInsteadOfThrowing()
    {
        PredictionQueue queue = CreateQueue(out _);

        // A movement body this build cannot interpret must degrade to idle, never throw on the frame
        // path: the direction is non-cardinal while the view claims to be moving.
        var inconsistent = new MovementView(Start().World, Direction.None, MovementPace.Walk, Moving: true);

        queue.Reconcile(Start(), inconsistent, ackInputSequence: 1);

        Assert.False(queue.Movement.Moving);
        queue.AdvanceTick();
        Assert.Equal(Start(), queue.Position);
    }

    [Fact]
    public void Reject_RemovesTheCommandAndForcesACorrection()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));
        queue.AdvanceTick();
        queue.AdvanceTick();
        Assert.Equal(Start().World.Translate(1 * WalkPerTick, 0), queue.Position.World);

        // The command was already started, so removing it must undo its movement and report a correction
        // even though the delta is below the smoothing threshold.
        Assert.True(queue.Reject(1));

        Assert.Equal(0, queue.UnackedCount);
        Assert.Equal(Start(), queue.Position);
        Assert.NotNull(queue.Correction);
        Assert.False(queue.Movement.Moving);
    }

    [Fact]
    public void ApplyRejection_UsesTheServerEvent()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));
        queue.Enqueue(Move(2, Direction.Right));
        queue.AdvanceTick();

        var rejected = new CommandRejectedEvent(Actor, 1, CommandRejectionReason.InvalidState, Tick.Zero);

        Assert.True(queue.ApplyRejection(rejected));

        // The rejected command is gone; the interval is replayed, which starts the next pending command
        // without integrating it on that same tick.
        Assert.Equal(1, queue.UnackedCount);
        Assert.True(queue.Movement.Moving);
        Assert.Equal(Start().World, queue.Position.World);
    }

    [Fact]
    public void Reject_AnUnknownOrAcknowledgedSequence_IsIgnored()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));

        Assert.False(queue.Reject(9));
    }

    [Fact]
    public void BlockedStep_IsANoOpLocally()
    {
        PredictionQueue queue = CreateQueue(out FakeCollision collision);
        collision.Block(new TilePosition(1, 0));
        queue.Enqueue(Move(1, Direction.Right));

        queue.AdvanceTick();

        Assert.Equal(Start(), queue.Position);
        Assert.False(queue.Movement.Moving);
        Assert.Equal(1, queue.UnackedCount);
    }

    [Fact]
    public void Reconcile_WithOneIntervalOfLatency_ReproducesTheServerState()
    {
        var server = new TickServer(Start());
        PredictionQueue queue = new(Actor, Start(), server.Collision, Rules);
        TickSnapshot first = server.Capture();
        uint sequence = 0;

        RunInterval(server, queue, ref sequence, fromTick: 0);
        queue.Reconcile(first.Position, first.Movement, first.Ack);

        // One interval of lead is reproduced exactly from the state the snapshot describes.
        Assert.Equal(server.Position, queue.Position);
        Assert.Equal(0, queue.TicksSinceAuthority);

        TickSnapshot second = server.Capture();
        RunInterval(server, queue, ref sequence, fromTick: 8);
        queue.Reconcile(second.Position, second.Movement, second.Ack);

        Assert.Equal(server.Position, queue.Position);
        Assert.Equal(0, queue.TicksSinceAuthority);

        static void RunInterval(TickServer server, PredictionQueue queue, ref uint sequence, int fromTick)
        {
            for (var tick = fromTick; tick < fromTick + 8; tick++)
            {
                if (tick % 4 == 0)
                {
                    sequence++;
                    PendingCommand command = Move(sequence, Direction.Right);
                    queue.Enqueue(command);
                    server.Receive(command);
                }

                queue.AdvanceTick();
                server.Tick();
            }
        }
    }

    [Fact]
    public void Reconcile_WithZeroLatencyArrival_AdoptsTheAuthoritativeStateWithoutReplay()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));
        queue.AdvanceTick();
        queue.AdvanceTick();

        var authoritative = new Position(
            Map,
            new TilePosition(2, 0),
            new WorldPosition((2 * 1024) + 512, 512),
            Direction.Right);

        PredictionReconcileResult first = queue.Reconcile(authoritative, null, ackInputSequence: 1);
        Assert.Equal(0, first.ReplayedCommands);

        // A snapshot that arrives at the same boundary as the previous reconciliation is at "now": zero
        // local ticks have elapsed, so the replay is empty and the authoritative state is adopted exactly.
        // The complementary one-interval case is pinned by Reconcile_WithOneIntervalOfLatency.
        PredictionReconcileResult zero = queue.Reconcile(authoritative, null, ackInputSequence: 1);

        Assert.Equal(0, zero.ReplayedCommands);
        Assert.Equal(0, zero.DroppedCommands);
        Assert.Equal(authoritative, queue.Position);
        Assert.Equal(0, queue.TicksSinceAuthority);
    }

    [Fact]
    public void NoDrift_AfterOneThousandTicks()
    {
        var server = new TickServer(Start());
        PredictionQueue queue = new(Actor, Start(), server.Collision, Rules);
        Direction[] directions = [Direction.Right, Direction.Down, Direction.Left, Direction.Up];
        var snapshots = new Queue<TickSnapshot>();

        for (var tick = 0; tick < 1000; tick++)
        {
            PendingCommand Command(uint sequence)
            {
                Direction direction = directions[(sequence - 1) % directions.Length];
                return Move(sequence, direction);
            }

            // A snapshot captured one interval ago is applied at the start of the interval it describes
            // the beginning of, exactly as a snapshot that arrives one interval late.
            if (tick % 8 == 0)
            {
                snapshots.Enqueue(server.Capture());
                if (snapshots.Count > 1)
                {
                    TickSnapshot snapshot = snapshots.Dequeue();
                    queue.Reconcile(snapshot.Position, snapshot.Movement, snapshot.Ack);
                }
            }

            if (tick % 4 == 0)
            {
                PendingCommand command = Command((uint)((tick / 4) + 1));

                // Deliver with no latency beyond the tick itself so the server applies the same command
                // the client does on the same tick.
                queue.Enqueue(command);
                server.Receive(command);
            }

            queue.AdvanceTick();
            server.Tick();
        }

        Assert.Equal(server.Position, queue.Position);
    }

    [Fact]
    public void PredictionsLead_NeverExceedsOneInFlightStep()
    {
        var server = new TickServer(Start());
        PredictionQueue queue = new(Actor, Start(), server.Collision, Rules);
        var snapshots = new Queue<TickSnapshot>();
        var leads = new List<long>();
        uint sequence = 0;

        for (var tick = 0; tick < 400; tick++)
        {
            if (tick % 8 == 0)
            {
                snapshots.Enqueue(server.Capture());
                if (snapshots.Count > 1)
                {
                    TickSnapshot snapshot = snapshots.Dequeue();
                    queue.Reconcile(snapshot.Position, snapshot.Movement, snapshot.Ack);
                    leads.Add(SquareDistance(queue.Position.World, server.Position.World));
                }
            }

            if (tick % 4 == 0)
            {
                sequence++;
                PendingCommand command = Move(sequence, Direction.Right);
                queue.Enqueue(command);
                server.ReceiveDelayed(command, delayTicks: 3);
            }

            queue.AdvanceTick();
            server.Tick();
        }

        long bound = (long)WorldUnits.PerTile * WorldUnits.PerTile;
        Assert.All(leads, lead => Assert.True(lead <= bound, $"lead was {lead} squared units"));

        // A permanent rubber-band would grow the lead over time; compare the start and the end of the run.
        long early = leads[4];
        long late = leads[^1];
        Assert.True(Math.Abs(late - early) <= bound, $"lead drifted from {early} to {late}");

        Assert.True(queue.UnackedCount <= 8, $"unacked grew to {queue.UnackedCount}");
        Assert.False(queue.Movement.Moving && queue.PendingMoveCommands > 1);
    }

    [Fact]
    public void Replay_IsDeterministicForTheSameAuthorityAndInterval()
    {
        PredictionQueue first = CreateQueue(out _);
        PredictionQueue second = CreateQueue(out _);

        foreach (PredictionQueue queue in new[] { first, second })
        {
            for (uint sequence = 1; sequence <= 4; sequence++)
            {
                queue.Enqueue(Move(sequence, Direction.Right));
            }

            queue.AdvanceTick();
            queue.AdvanceTick();
            queue.AdvanceTick();
            queue.Reconcile(Start(), null, ackInputSequence: 0);
        }

        Assert.Equal(first.Position, second.Position);
        Assert.Equal(first.Movement, second.Movement);
        Assert.Equal(Start().World.Translate(2 * WalkPerTick, 0), first.Position.World);

        // A snapshot that reports no elapsed interval adopts the authoritative state exactly: nothing is
        // re-simulated, so the prediction can never accumulate error across a stalled stream.
        first.Reconcile(Start(), null, ackInputSequence: 0);
        Assert.Equal(Start(), first.Position);
        Assert.Equal(0, first.TicksSinceAuthority);
    }

    [Fact]
    public void Reset_RestartsFromTheAuthoritativePlacement()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(Move(1, Direction.Right));
        queue.AdvanceTick();

        var rest = Start();
        queue.Reset(rest);

        Assert.Equal(0, queue.UnackedCount);
        Assert.Equal(0u, queue.LastAckedSequence);
        Assert.Equal(rest, queue.Position);
        Assert.Null(queue.Correction);
        Assert.Equal(0, queue.TicksSinceAuthority);
    }

    [Fact]
    public void Reset_WithAnInFlightMovement_ResumesIt()
    {
        PredictionQueue queue = CreateQueue(out _);
        var inFlight = new MovementView(
            new WorldPosition(1536, 512),
            Direction.Right,
            MovementPace.Walk,
            Moving: true);

        queue.Reset(Start(), inFlight);
        queue.AdvanceTick();

        Assert.Equal(Start().World.Translate(WalkPerTick, 0), queue.Position.World);
        Assert.True(queue.Movement.Moving);
    }

    [Fact]
    public void Enqueue_ZeroSequence_IsRejected()
    {
        PredictionQueue queue = CreateQueue(out _);

        Assert.Throws<ArgumentException>(() => queue.Enqueue(Move(0, Direction.Right)));
    }

    [Fact]
    public void AdvanceVisual_RejectsNegativeTime()
    {
        PredictionQueue queue = CreateQueue(out _);

        Assert.Throws<ArgumentOutOfRangeException>(() => queue.AdvanceVisual(-1));
    }

    [Fact]
    public void Constructor_IsValidated()
    {
        FakeCollision collision = new();

        Assert.Throws<ArgumentNullException>(() => new PredictionQueue(Actor, Start(), null!, Rules));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PredictionQueue(EntityHandle.None, Start(), collision, Rules));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PredictionQueue(Actor, Start(), collision, Rules, correctionThresholdUnits: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PredictionQueue(Actor, Start(), collision, Rules, correctionDurationMilliseconds: -1));
    }

    [Fact]
    public void Diagnostics_CountWhatThePipelineDid()
    {
        PredictionQueue queue = CreateQueue(out _);
        var diagnostics = new ClientDiagnostics();

        queue.Enqueue(Move(1, Direction.Right));
        diagnostics.RecordCommandsGenerated(1);
        diagnostics.RecordSnapshotApplied(1, 0, 0);

        queue.AdvanceTick();

        var authoritative = new Position(
            Map,
            new TilePosition(30, 30),
            new WorldPosition((30 * 1024) + 512, (30 * 1024) + 512),
            Direction.Right);

        PredictionReconcileResult result = queue.Reconcile(authoritative, null, ackInputSequence: 1);
        if (result.CorrectionStarted)
        {
            diagnostics.RecordCorrection();
        }

        diagnostics.RecordCommandRejected();
        diagnostics.RecordSnapshotSuperseded();
        diagnostics.RecordKeyframeRequested();

        ClientDiagnosticsSnapshot snapshot = diagnostics.Capture(replicaEntities: 2, unackedCommands: queue.UnackedCount);

        Assert.Equal(1, snapshot.SnapshotsApplied);
        Assert.Equal(1, snapshot.SnapshotsSuperseded);
        Assert.Equal(1, snapshot.KeyframeRequests);
        Assert.Equal(1, snapshot.CommandsGenerated);
        Assert.Equal(1, snapshot.CommandsRejected);
        Assert.Equal(1, snapshot.Corrections);
        Assert.Equal(1, snapshot.EntitiesSpawned);
        Assert.Equal(0, snapshot.EntitiesUpdated);
        Assert.Equal(0, snapshot.EntitiesDespawned);
        Assert.Equal(2, snapshot.ReplicaEntities);
        Assert.Equal(0, snapshot.UnackedCommands);

        diagnostics.Reset();
        Assert.Equal(0, diagnostics.Capture(0, 0).SnapshotsApplied);
    }

    private static PredictionQueue CreateQueue(out FakeCollision collision)
    {
        collision = new FakeCollision();
        return new PredictionQueue(Actor, Start(), collision, Rules);
    }

    private static Position Start()
    {
        return new Position(Map, TilePosition.Zero, new WorldPosition(512, 512), Direction.Right);
    }

    private static PendingCommand Move(uint sequence, Direction direction)
    {
        return PendingCommand.Move(sequence, direction, MovementMode.Walk);
    }

    private static long SquareDistance(WorldPosition left, WorldPosition right) => left.DistanceSquared(right);

    /// <summary>One server state captured for delivery to the client.</summary>
    private readonly record struct TickSnapshot(Position Position, MovementView? Movement, uint Ack);

    /// <summary>
    /// An independent per-tick server: it starts at most one buffered command per idle tick and advances
    /// the kernel once per tick, exactly like a zone.
    /// </summary>
    private sealed class TickServer
    {
        private readonly List<PendingCommand> _pending = [];
        private readonly List<(int DueTick, PendingCommand Command)> _delayed = [];
        private int _next;
        private MovementComponent _movement;

        public TickServer(Position start)
        {
            Position = start;
            Collision = new FakeCollision(width: 256, height: 256);
            _movement = PredictedPlayerState.At(start).Movement;
        }

        public FakeCollision Collision { get; }

        public Position Position { get; private set; }

        public uint LastStartedSequence { get; private set; }

        public MovementView? MovementView =>
            _movement.Moving
                ? new MovementView(
                    _movement.Target,
                    _movement.Direction,
                    _movement.Mode == MovementMode.Run ? MovementPace.Run : MovementPace.Walk,
                    Moving: true)
                : null;

        public int TickCount { get; private set; }

        public void Receive(PendingCommand command) => _pending.Add(command);

        public void ReceiveDelayed(PendingCommand command, int delayTicks) =>
            _delayed.Add((TickCount + delayTicks, command));

        public TickSnapshot Capture() => new(Position, MovementView, LastStartedSequence);

        public void Tick()
        {
            for (var index = 0; index < _delayed.Count; index++)
            {
                if (_delayed[index].DueTick <= TickCount)
                {
                    _pending.Add(_delayed[index].Command);
                    _delayed.RemoveAt(index);
                    index--;
                }
            }

            // ADR-040a: the authoritative tick advances the in-flight step before it starts a command
            // accepted for this tick. Starting first would make the reference diverge from the client.
            var step = CryBits.Simulation.Movement.Steps.MovementKernel.Advance(Position, _movement, Rules);
            Position = step.Position;
            _movement = step.Movement;

            if (!_movement.Moving)
            {
                while (_next < _pending.Count)
                {
                    PendingCommand command = _pending[_next];
                    _next++;

                    if (command.Kind != ClientCommandKind.Move)
                    {
                        continue;
                    }

                    var start = CryBits.Simulation.Movement.Steps.MovementKernel.Start(
                        Position,
                        _movement,
                        command.Direction,
                        command.Mode,
                        Collision,
                        Rules);

                    if (start.Started)
                    {
                        Position = start.Position;
                        _movement = start.Movement;
                        LastStartedSequence = command.Sequence;
                    }

                    break;
                }
            }

            TickCount++;
        }
    }
}
