using CryBits.Client.Runtime.Diagnostics;
using CryBits.Client.Runtime.Input;
using CryBits.Client.Runtime.Prediction;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Movement.Collision;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Client.Tests.Prediction;

/// <summary>Prediction, replay, reconciliation, and visual correction.</summary>
public sealed class PredictionQueueTests
{
    private static readonly EntityHandle Actor = new(1, 1);
    private static readonly MapId Map = new(Guid.Parse("55555555-5555-4555-8555-555555555555"));
    private static readonly MovementRules Rules = new(
        walkUnitsPerTick: 256,
        runUnitsPerTick: 512,
        diagonalCostNumerator: 2,
        diagonalCostDenominator: 2);

    [Fact]
    public void Enqueue_AppliesTheStepImmediately()
    {
        PredictionQueue queue = CreateQueue(out _);

        Assert.True(queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk)));

        Assert.Equal(1, queue.UnackedCount);
        Assert.Equal(new TilePosition(1, 0), queue.Position.Tile);
        Assert.Equal(new WorldPosition(1024 + 512, 512), queue.Position.World);
        Assert.False(queue.Movement.Moving);
    }

    [Fact]
    public void Enqueue_IsIgnoredOnceTheSequenceWasAcknowledged()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));
        queue.Reconcile(queue.Position, ackInputSequence: 1);

        Assert.False(queue.Enqueue(PendingCommand.Move(1, Direction.Left, MovementMode.Walk)));
    }

    [Fact]
    public void Reconcile_DropsAcknowledgedCommandsAndReplaysTheRest()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));
        queue.Enqueue(PendingCommand.Move(2, Direction.Right, MovementMode.Walk));
        Position afterTwo = queue.Position;
        queue.Enqueue(PendingCommand.Move(3, Direction.Right, MovementMode.Walk));

        PredictionReconcileResult result = queue.Reconcile(afterTwo, ackInputSequence: 2);

        Assert.Equal(2, result.DroppedCommands);
        Assert.Equal(1, result.ReplayedCommands);
        Assert.Equal(1, queue.UnackedCount);
        Assert.Equal(2u, queue.LastAckedSequence);
        Assert.Equal(new TilePosition(3, 0), queue.Position.Tile);
        Assert.Equal(afterTwo.Tile, queue.AuthoritativePosition.Tile);
    }

    [Fact]
    public void Reconcile_ServerCorrection_ReplaysFromTheAuthoritativePosition()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));
        queue.Enqueue(PendingCommand.Move(2, Direction.Down, MovementMode.Walk));

        // The server processed command 1 but was pushed to a different tile: the client must adopt the
        // authoritative tile and replay only command 2 from there.
        var authoritative = new Position(Map, new TilePosition(4, 4), new WorldPosition((4 * 1024) + 512, (4 * 1024) + 512), Direction.Right);
        PredictionReconcileResult result = queue.Reconcile(authoritative, ackInputSequence: 1);

        Assert.Equal(1, result.DroppedCommands);
        Assert.Equal(1, result.ReplayedCommands);
        Assert.Equal(new TilePosition(4, 5), queue.Position.Tile);
        Assert.Equal(authoritative.Map, queue.Position.Map);
    }

    [Fact]
    public void Reconcile_ALargeCorrection_IsSmoothedVisually()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));

        var authoritative = new Position(Map, new TilePosition(20, 20), new WorldPosition((20 * 1024) + 512, (20 * 1024) + 512), Direction.Right);
        PredictionReconcileResult result = queue.Reconcile(authoritative, ackInputSequence: 1);

        Assert.True(result.CorrectionStarted);
        Assert.NotNull(queue.Correction);
        Assert.Equal(authoritative.World, queue.Position.World);

        WorldPosition atStart = queue.RenderWorldPosition;
        queue.AdvanceVisual(75);
        WorldPosition midway = queue.RenderWorldPosition;

        Assert.Equal(512 + 1024, atStart.X);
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
        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));
        Position predicted = queue.Position;

        var authoritative = predicted with { World = predicted.World.Translate(16, 0) };
        PredictionReconcileResult result = queue.Reconcile(authoritative, ackInputSequence: 1);

        Assert.False(result.CorrectionStarted);
        Assert.Null(queue.Correction);
        Assert.Equal(authoritative.World, queue.RenderWorldPosition);
    }

    [Fact]
    public void Reject_RemovesTheCommandAndForcesACorrection()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));
        queue.Enqueue(PendingCommand.Move(2, Direction.Right, MovementMode.Walk));
        queue.Enqueue(PendingCommand.Move(3, Direction.Down, MovementMode.Walk));

        Assert.True(queue.Reject(2));

        Assert.Equal(2, queue.UnackedCount);
        Assert.Equal(new TilePosition(1, 1), queue.Position.Tile);
        Assert.NotNull(queue.Correction);
    }

    [Fact]
    public void ApplyRejection_UsesTheServerEvent()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));
        queue.Enqueue(PendingCommand.Move(2, Direction.Right, MovementMode.Walk));

        var rejected = new CommandRejectedEvent(Actor, 1, CommandRejectionReason.InvalidState, Tick.Zero);

        Assert.True(queue.ApplyRejection(rejected));
        Assert.Equal(1, queue.UnackedCount);
        Assert.Equal(new TilePosition(1, 0), queue.Position.Tile);
    }

    [Fact]
    public void Reject_AnUnknownOrAcknowledgedSequence_IsIgnored()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));

        Assert.False(queue.Reject(9));
    }

    [Fact]
    public void BlockedStep_IsANoOpLocally()
    {
        PredictionQueue queue = CreateQueue(out FakeCollision collision);
        collision.Block(new TilePosition(1, 0));

        Assert.True(queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk)));

        Assert.Equal(TilePosition.Zero, queue.Position.Tile);
        Assert.Equal(1, queue.UnackedCount);
    }

    [Fact]
    public void Reconcile_WithLatency_ReplaysOnlyWhatTheServerHasNotApplied()
    {
        FakeCollision collision = new();
        Position start = Start();
        var server = new ServerSimulation(start, collision, Rules);
        PredictionQueue queue = new(Actor, start, collision, Rules);

        // Five commands are sent, but the reply that arrives covers only the first three.
        for (uint sequence = 1; sequence <= 5; sequence++)
        {
            PendingCommand command = PendingCommand.Move(sequence, Direction.Right, MovementMode.Walk);
            queue.Enqueue(command);
            if (sequence <= 3)
            {
                server.Apply(command);
            }
        }

        PredictionReconcileResult result = queue.Reconcile(server.Position, ackInputSequence: 3);

        // A snapshot's position always describes the state at its ack sequence, so the two commands the
        // server has not applied are replayed on top of it and the prediction does not move at all.
        Assert.Equal(3, result.DroppedCommands);
        Assert.Equal(2, result.ReplayedCommands);
        Assert.False(result.CorrectionStarted);
        Assert.Equal(0, result.DeltaUnits);
        Assert.Equal(new TilePosition(5, 0), queue.Position.Tile);
        Assert.Equal(2, queue.UnackedCount);
    }

    [Fact]
    public void Reconcile_AfterALostReply_CatchesUpWithoutDrift()
    {
        FakeCollision collision = new();
        Position start = Start();
        var server = new ServerSimulation(start, collision, Rules);
        PredictionQueue queue = new(Actor, start, collision, Rules);

        for (uint sequence = 1; sequence <= 4; sequence++)
        {
            PendingCommand command = PendingCommand.Move(sequence, Direction.Right, MovementMode.Walk);
            queue.Enqueue(command);
            server.Apply(command);
        }

        // The reply for sequence 4 never arrives; sequence 5 moves the character before sequence 6
        // answers. The client is behind, then catches up in one reconciliation.
        PendingCommand fifth = PendingCommand.Move(5, Direction.Down, MovementMode.Walk);
        queue.Enqueue(fifth);
        server.Apply(fifth);
        PendingCommand sixth = PendingCommand.Move(6, Direction.Right, MovementMode.Walk);
        queue.Enqueue(sixth);
        server.Apply(sixth);

        queue.Reconcile(server.Position, ackInputSequence: 6);

        Assert.Equal(0, queue.UnackedCount);
        Assert.Equal(server.Position, queue.Position);
        Assert.Equal(new TilePosition(5, 1), queue.Position.Tile);

        // A late, older reply cannot move the acknowledgement backwards.
        queue.Reconcile(start, ackInputSequence: 4);
        Assert.Equal(6u, queue.LastAckedSequence);
    }

    [Fact]
    public void NoDrift_AfterOneThousandReconciledCommands()
    {
        FakeCollision collision = new();
        Position start = Start();
        var server = new ServerSimulation(start, collision, Rules);
        PredictionQueue queue = new(Actor, start, collision, Rules);
        Direction[] directions = [Direction.Right, Direction.Down, Direction.Left, Direction.Up];

        for (uint sequence = 1; sequence <= 1000; sequence++)
        {
            Direction direction = directions[(sequence - 1) % directions.Length];
            PendingCommand command = PendingCommand.Move(sequence, direction, MovementMode.Walk);
            queue.Enqueue(command);
            server.Apply(command);

            // Every fourth command reconciles against a reply that lags by two, so two commands are
            // always replayed and any accumulation error would show up immediately.
            if (sequence % 4 == 0)
            {
                uint ack = sequence - 2;
                queue.Reconcile(server.PositionAfter(ack), ack);

                Assert.Equal(2, queue.UnackedCount);
                Assert.Equal(ack, queue.LastAckedSequence);
                Assert.Equal(server.Position, queue.Position);
            }
        }

        queue.Reconcile(server.PositionAfter(1000), 1000);

        Assert.Equal(server.Position, queue.Position);
        Assert.Equal(0, queue.UnackedCount);
        Assert.Equal(1000u, queue.LastAckedSequence);
    }

    [Fact]
    public void Replay_IsIdempotentForTheSameAuthorityAndQueue()
    {
        PredictionQueue queue = CreateQueue(out _);
        for (uint sequence = 1; sequence <= 4; sequence++)
        {
            queue.Enqueue(PendingCommand.Move(sequence, Direction.Right, MovementMode.Walk));
        }

        Position authoritative = queue.AuthoritativePosition;
        queue.Reconcile(authoritative, ackInputSequence: 0);
        Position first = queue.Position;
        queue.Reconcile(authoritative, ackInputSequence: 0);
        Position second = queue.Position;

        Assert.Equal(first, second);
    }

    [Fact]
    public void Reset_RestartsFromTheAuthoritativePlacement()
    {
        PredictionQueue queue = CreateQueue(out _);
        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));

        var rest = Start();
        queue.Reset(rest);

        Assert.Equal(0, queue.UnackedCount);
        Assert.Equal(0u, queue.LastAckedSequence);
        Assert.Equal(rest, queue.Position);
        Assert.Null(queue.Correction);
    }

    [Fact]
    public void Enqueue_ZeroSequence_IsRejected()
    {
        PredictionQueue queue = CreateQueue(out _);

        Assert.Throws<ArgumentException>(() => queue.Enqueue(PendingCommand.Move(0, Direction.Right, MovementMode.Walk)));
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

        queue.Enqueue(PendingCommand.Move(1, Direction.Right, MovementMode.Walk));
        diagnostics.RecordCommandsGenerated(1);
        diagnostics.RecordSnapshotApplied(1, 0, 0);

        var authoritative = new Position(Map, new TilePosition(30, 30), new WorldPosition((30 * 1024) + 512, (30 * 1024) + 512), Direction.Right);
        PredictionReconcileResult result = queue.Reconcile(authoritative, ackInputSequence: 1);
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

    /// <summary>
    /// An independent server model: it applies the same commands with the kernel, from its own state,
    /// and remembers the position each acknowledgement refers to.
    /// </summary>
    private sealed class ServerSimulation
    {
        private readonly IMapCollision _collision;
        private readonly MovementRules _rules;
        private readonly List<Position> _positions = [];
        private MovementComponent _movement;

        public ServerSimulation(Position start, IMapCollision collision, MovementRules rules)
        {
            Position = start;
            _collision = collision;
            _rules = rules;
            _movement = PredictedPlayerState.At(start).Movement;
            _positions.Add(start);
        }

        public Position Position { get; private set; }

        public Position PositionAfter(uint sequence) => _positions[(int)sequence];

        public void Apply(PendingCommand command)
        {
            var start = CryBits.Simulation.Movement.Steps.MovementKernel.Start(
                Position,
                _movement,
                command.Direction,
                command.Mode,
                _collision,
                _rules);

            if (start.Started)
            {
                Position = start.Position;
                _movement = start.Movement;

                while (_movement.Moving)
                {
                    var step = CryBits.Simulation.Movement.Steps.MovementKernel.Advance(Position, _movement, _rules);
                    Position = step.Position;
                    _movement = step.Movement;
                }
            }

            _positions.Add(Position);
        }
    }
}
