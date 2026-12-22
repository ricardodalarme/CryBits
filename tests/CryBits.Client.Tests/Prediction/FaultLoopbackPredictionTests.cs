using System.Buffers;
using System.Buffers.Binary;
using CryBits.Client.Runtime.Input;
using CryBits.Client.Runtime.Prediction;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Net.Abstractions;
using CryBits.Net.Channels;
using CryBits.Net.Diagnostics;
using CryBits.Net.Loopback;
using CryBits.Presentation.Views;
using CryBits.Protocol.Framing;
using CryBits.Protocol.Messages;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Movement.Steps;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Client.Tests.Prediction;

/// <summary>
/// Prediction under deterministic loopback latency and loss: bounded correction, rejected command
/// replay, convergence, and a deterministic scenario hash over the final state.
/// </summary>
public sealed class FaultLoopbackPredictionTests
{
    private static readonly EntityHandle ActorHandle = new(1, 1);
    private static readonly WireEntityId ActorAlias = new(1);
    private static readonly MapId Map = new(Guid.Parse("f0f0f0f0-f0f0-4f0f-8f0f-f0f0f0f0f0f0"));
    private static readonly MovementRules Rules = new(
        walkUnitsPerTick: 256,
        runUnitsPerTick: 512,
        diagonalCostNumerator: 2,
        diagonalCostDenominator: 2);
    private static readonly TimeSpan TickStep = TimeSpan.FromMilliseconds(10);
    private const int TotalTicks = 1000;
    private const uint RejectedSequence = 25;
    private const int SnapshotIntervalTicks = 5;
    private const int SnapshotHoldTicks = 5;

    [Fact]
    public async Task Latency_and_loss_converges_after_1000_ticks_with_bounded_correction_and_replay()
    {
        ScenarioResult first = await RunScenarioAsync();
        ScenarioResult second = await RunScenarioAsync();

        Assert.Equal(first, second);
        Assert.True(first.TotalTicks >= TotalTicks);
        Assert.Equal(first.ServerPosition, first.ClientPosition);
        Assert.True(first.Corrections > 0, "no correction was exercised under latency and loss");
        Assert.True(first.MaxUnacked <= 64, $"the unacked command queue grew to {first.MaxUnacked}");
        Assert.True(first.MaxDelta <= BoundSquared(), $"correction delta {first.MaxDelta} exceeded the bound");
        Assert.True(first.RejectionReplayed, "the rejected command was not replayed out of the prediction");
        Assert.True(first.RejectionCorrection, "the rejection did not force a visual correction");
        Assert.Equal(1, first.RejectionsReceived);
        Assert.True(first.DroppedEvents > 0, "the deterministic loopback injected no losses");
        Assert.True(first.Retransmits > 0, "the reliable command stream never retransmitted");
        Assert.NotEqual(0UL, first.Hash);
        Assert.NotEqual(0UL, second.Hash);
    }

    private static long BoundSquared()
    {
        long bound = 2L * WorldUnits.PerTile;
        return bound * bound;
    }

    private static async Task<ScenarioResult> RunScenarioAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var options = new LoopbackNetworkOptions
        {
            Latency = TimeSpan.FromMilliseconds(10),
            Jitter = TimeSpan.FromMilliseconds(3),
            LossPermille = 60,
            DuplicationPermille = 0,
            ReorderPermille = 0,
            FaultSeed = 0x5EEDC0DEUL,
            MaxTransmissionAttempts = 64,
            RecordTrace = true,
            Control = new ChannelQueueOptions(128, BackpressurePolicy.Await),
            Commands = new ChannelQueueOptions(128, BackpressurePolicy.Await),
            Bulk = new ChannelQueueOptions(128, BackpressurePolicy.Await),
            Snapshots = new ChannelQueueOptions(128, BackpressurePolicy.Await),
        };

        var network = new LoopbackNetwork(options);
        var address = new TransportAddress("127.0.0.1", 5100);
        LoopbackTransportListener listener = network.CreateListener(address);
        ITransportClient clientTransport = network.CreateClient(faultSeed: 11);

        ISessionChannel clientChannel = await clientTransport.ConnectAsync(address, ct);
        ISessionChannel serverChannel = await listener.AcceptAsync(ct);

        Position start = new(Map, TilePosition.Zero, new WorldPosition(512, 512), Direction.Right);
        FakeCollision collision = new(width: 256, height: 256);
        var queue = new PredictionQueue(ActorHandle, start, collision, Rules);
        var server = new FaultServer(start, collision, RejectedSequence);

        var focus = new MutableUiFocusSource();
        var router = new InputRouter(focus);
        var generator = new CommandGenerator(ActorHandle, ticksPerSecond: 60, samplesPerSecond: 15);
        var encoder = new ClientCommandEncoder(ActorHandle, ActorAlias);
        var payload = new ArrayBufferWriter<byte>(64);

        var clientState = new DrainState();
        var serverState = new DrainState();

        long maxDelta = 0;
        int corrections = 0;
        int maxUnacked = 0;
        int rejectionsReceived = 0;
        bool rejectionReplayed = false;
        bool rejectionCorrection = false;
        uint lastCommand = 0;

        Direction[] directions = [Direction.Right, Direction.Down, Direction.Left, Direction.Up];
        var tick = 0;

        while (tick < TotalTicks)
        {
            // Drive the real input pipeline on the sample ticks.
            Direction direction = directions[(tick / 60) % directions.Length];
            router.SetMove(direction, tick % 120 < 60 ? MovementMode.Walk : MovementMode.Run);

            foreach (PendingCommand command in generator.Generate(tick, router.Capture()))
            {
                Assert.True(queue.Enqueue(command));
                lastCommand = command.Sequence;

                Assert.True(
                    encoder.TryEncode(
                        new MoveCommand(ActorHandle, command.Sequence, command.Direction, command.Mode),
                        payload,
                        out CommandEncodeError error),
                    error.Detail);

                await clientChannel.SendAsync(
                    payload.WrittenMemory,
                    new SendOptions(ChannelKind.Commands, DeliveryMode.ReliableUnordered),
                    ct);
                payload.ResetWrittenCount();
            }

            queue.AdvanceTick();
            server.Tick();

            if (server.TickCount % SnapshotIntervalTicks == 0)
            {
                await SendSnapshotAsync(server, serverChannel, ct);
            }

            network.Pump(TickStep);
            tick++;

            await DrainAsync(
                network,
                serverChannel,
                serverState,
                result =>
                {
                    FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(result.Payload));
                    Assert.True(frame.Success);
                    Assert.Equal(MessageIds.Move, frame.Header.MessageId);
                    Assert.True(
                        MessageRegistry.TryRead(MessageIds.Move, frame.Payload.ToArray(), out object? decoded));
                    var move = Assert.IsType<Move>(decoded);
                    server.Receive(new PendingCommand(
                        move.Sequence,
                        ClientCommandKind.Move,
                        (Direction)(byte)move.Direction,
                        (MovementMode)(byte)move.Mode,
                        Slot: 0));
                },
                ct);

            while (server.TakeRejected() is { } rejected)
            {
                await SendRejectionAsync(rejected.Sequence, serverChannel, ct);
            }

            await DrainAsync(
                network,
                clientChannel,
                clientState,
                result =>
                {
                    if (result.Channel == ChannelKind.Snapshots)
                    {
                        Reconcile(queue, result.Payload.Span, ref maxDelta, ref corrections);
                        return;
                    }

                    if (result.Channel == ChannelKind.Control)
                    {
                        HandleRejection(
                            queue,
                            result.Payload.Span,
                            ref rejectionsReceived,
                            ref rejectionReplayed,
                            ref rejectionCorrection);
                    }
                },
                ct);

            if (queue.UnackedCount > maxUnacked)
            {
                maxUnacked = queue.UnackedCount;
            }

        }

        // Stop issuing input and converge: with no pending commands the predicted state must equal the
        // authoritative state once the last acknowledgement and its snapshot have been delivered.
        var guard = 0;
        while (!IsConverged(queue, server, lastCommand) && guard < 400)
        {
            queue.AdvanceTick();
            server.Tick();

            if (server.TickCount % SnapshotIntervalTicks == 0)
            {
                await SendSnapshotAsync(server, serverChannel, ct);
            }

            network.Pump(TickStep);
            tick++;
            guard++;

            await DrainAsync(
                network,
                serverChannel,
                serverState,
                result =>
                {
                    FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(result.Payload));
                    Assert.True(frame.Success);
                    Assert.True(
                        MessageRegistry.TryRead(MessageIds.Move, frame.Payload.ToArray(), out object? decoded));
                    var move = Assert.IsType<Move>(decoded);
                    server.Receive(new PendingCommand(
                        move.Sequence,
                        ClientCommandKind.Move,
                        (Direction)(byte)move.Direction,
                        (MovementMode)(byte)move.Mode,
                        Slot: 0));
                },
                ct);

            while (server.TakeRejected() is { } rejected)
            {
                await SendRejectionAsync(rejected.Sequence, serverChannel, ct);
            }

            await DrainAsync(
                network,
                clientChannel,
                clientState,
                result =>
                {
                    if (result.Channel == ChannelKind.Snapshots)
                    {
                        Reconcile(queue, result.Payload.Span, ref maxDelta, ref corrections);
                        return;
                    }

                    if (result.Channel == ChannelKind.Control)
                    {
                        HandleRejection(
                            queue,
                            result.Payload.Span,
                            ref rejectionsReceived,
                            ref rejectionReplayed,
                            ref rejectionCorrection);
                    }
                },
                ct);
        }

        Assert.True(
            IsConverged(queue, server, lastCommand),
            $"the prediction did not converge (client={queue.Position}, server={server.Position}, unacked={queue.UnackedCount}, acked={queue.LastAckedSequence}, last={lastCommand}).");

        int dropped = 0;
        int retransmits = 0;
        foreach (TransportTraceEntry entry in network.Trace.Entries)
        {
            if (entry.Event == TransportTraceEvent.Dropped)
            {
                dropped++;
            }
            else if (entry.Event == TransportTraceEvent.Retransmitted)
            {
                retransmits++;
            }
        }

        var hasher = new StateHasher();
        hasher.Append(server.TickCount);
        hasher.Append(server.Position.Tile.X);
        hasher.Append(server.Position.Tile.Y);
        hasher.Append(server.Position.World.X);
        hasher.Append(server.Position.World.Y);
        hasher.Append((byte)server.Position.Facing);
        hasher.Append(queue.Position.Tile.X);
        hasher.Append(queue.Position.Tile.Y);
        hasher.Append(queue.Position.World.X);
        hasher.Append(queue.Position.World.Y);
        hasher.Append((byte)queue.Position.Facing);
        hasher.Append(queue.LastAckedSequence);
        hasher.Append((ulong)maxDelta);
        hasher.Append(corrections);

        await clientChannel.DisposeAsync();
        await serverChannel.DisposeAsync();
        await clientTransport.DisposeAsync();
        await listener.DisposeAsync();

        return new ScenarioResult(
            server.Position,
            queue.Position,
            hasher.Value,
            maxDelta,
            corrections,
            rejectionReplayed,
            rejectionCorrection,
            maxUnacked,
            dropped,
            retransmits,
            rejectionsReceived,
            lastCommand,
            tick);
    }

    private static bool IsConverged(PredictionQueue queue, FaultServer server, uint lastCommand) =>
        lastCommand != 0
        && queue.UnackedCount == 0
        && queue.LastAckedSequence == lastCommand
        && server.ProcessedThrough(lastCommand)
        && queue.Position == server.Position;

    private static void Reconcile(
        PredictionQueue queue,
        ReadOnlySpan<byte> payload,
        ref long maxDelta,
        ref int corrections)
    {
        Assert.True(payload.Length == FaultServer.SnapshotSize);
        _ = queue.AdvanceVisual(1000);
        ulong tick = BinaryPrimitives.ReadUInt64LittleEndian(payload);
        uint ack = BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]);
        int tileX = BinaryPrimitives.ReadInt32LittleEndian(payload[12..]);
        int tileY = BinaryPrimitives.ReadInt32LittleEndian(payload[16..]);
        int worldX = BinaryPrimitives.ReadInt32LittleEndian(payload[20..]);
        int worldY = BinaryPrimitives.ReadInt32LittleEndian(payload[24..]);
        var facing = (Direction)payload[28];
        bool moving = payload[29] != 0;
        int targetX = BinaryPrimitives.ReadInt32LittleEndian(payload[30..]);
        int targetY = BinaryPrimitives.ReadInt32LittleEndian(payload[34..]);
        var direction = (Direction)payload[38];
        var pace = (MovementPace)payload[39];

        _ = tick;
        var authoritative = new Position(
            Map,
            new TilePosition(tileX, tileY),
            new WorldPosition(worldX, worldY),
            facing);
        MovementView? movement = moving
            ? new MovementView(new WorldPosition(targetX, targetY), direction, pace, Moving: true)
            : null;

        PredictionReconcileResult result = queue.Reconcile(authoritative, movement, ack);
        if (result.CorrectionStarted)
        {
            corrections++;
        }

        if (result.DeltaUnits > maxDelta)
        {
            maxDelta = result.DeltaUnits;
        }
    }

    private static void HandleRejection(
        PredictionQueue queue,
        ReadOnlySpan<byte> payload,
        ref int rejectionsReceived,
        ref bool rejectionReplayed,
        ref bool rejectionCorrection)
    {
        FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(payload.ToArray()));
        Assert.True(frame.Success);
        Assert.Equal(MessageIds.CommandRejected, frame.Header.MessageId);
        Assert.True(
            MessageRegistry.TryRead(
                MessageIds.CommandRejected,
                frame.Payload.ToArray(),
                out object? decoded));
        var rejection = Assert.IsType<CommandRejected>(decoded);
        rejectionsReceived++;

        bool removed = queue.ApplyRejection(
            new CommandRejectedEvent(
                ActorHandle,
                rejection.Sequence,
                (CryBits.Simulation.Contracts.Commands.CommandRejectionReason)(byte)rejection.Reason,
                new CryBits.Core.Time.Tick((long)rejection.Tick)));

        if (rejection.Sequence == RejectedSequence && removed)
        {
            rejectionReplayed = true;
            rejectionCorrection = queue.Correction is not null;
        }

        _ = queue.AdvanceVisual(1000);
    }

    private static async Task SendSnapshotAsync(
        FaultServer server,
        ISessionChannel channel,
        CancellationToken ct)
    {
        if (server.HoldingSnapshots)
        {
            return;
        }

        byte[] snapshot = server.CaptureSnapshot();
        await channel.SendAsync(
            snapshot,
            new SendOptions(ChannelKind.Snapshots, DeliveryMode.Unreliable),
            ct);
    }

    private static async Task SendRejectionAsync(
        uint sequence,
        ISessionChannel channel,
        CancellationToken ct)
    {
        var payload = new ArrayBufferWriter<byte>(32);
        Assert.True(
            MessageRegistry.TryWrite(
                MessageIds.CommandRejected,
                new CommandRejected(
                    ActorAlias.Value,
                    sequence,
                    WireCommandRejectionReason.InvalidState,
                    0),
                payload));

        var framed = new ArrayBufferWriter<byte>(64);
        FrameCodec.Write(
            framed,
            FrameCodec.CreateHeader(
                MessageIds.CommandRejected,
                FrameFlags.None,
                MessageChannel.Control,
                sequence,
                payload.WrittenSpan),
            payload.WrittenSpan);

        await channel.SendAsync(
            framed.WrittenMemory,
            new SendOptions(ChannelKind.Control, DeliveryMode.ReliableOrdered),
            ct);
    }

    private static async Task DrainAsync(
        LoopbackNetwork network,
        ISessionChannel channel,
        DrainState state,
        Action<TransportReceiveResult> onResult,
        CancellationToken ct)
    {
        CountDelivered(network, channel.Id, state);

        while (state.Consumed < state.Delivered)
        {
            TransportReceiveResult result;

            if (state.Pending is not null)
            {
                result = await state.Pending;
                state.Pending = null;
            }
            else
            {
                ValueTask<TransportReceiveResult> receive = channel.ReceiveAsync(ct);
                if (receive.IsCompletedSuccessfully)
                {
                    result = receive.Result;
                }
                else
                {
                    state.Pending = receive.AsTask();
                    result = await state.Pending;
                    state.Pending = null;
                }
            }

            Assert.True(result.Success, result.Error?.ToString());
            onResult(result);
            state.Consumed++;
        }
    }

    private static int CountDelivered(LoopbackNetwork network, SessionId session, DrainState state)
    {
        IReadOnlyList<TransportTraceEntry> entries = network.Trace.Entries;
        var count = 0;

        for (var index = state.TraceCursor; index < entries.Count; index++)
        {
            TransportTraceEntry entry = entries[index];
            if (entry.Event == TransportTraceEvent.Delivered
                && entry.Session == session
                && entry.FragmentCount == 1)
            {
                count++;
            }
        }

        state.TraceCursor = entries.Count;
        state.Delivered += count;
        return count;
    }

    private sealed class DrainState
    {
        public Task<TransportReceiveResult>? Pending { get; set; }

        public int TraceCursor { get; set; }

        public int Consumed { get; set; }

        public int Delivered { get; set; }
    }

    private sealed record ScenarioResult(
        Position ServerPosition,
        Position ClientPosition,
        ulong Hash,
        long MaxDelta,
        int Corrections,
        bool RejectionReplayed,
        bool RejectionCorrection,
        int MaxUnacked,
        int DroppedEvents,
        int Retransmits,
        int RejectionsReceived,
        uint LastCommand,
        int TotalTicks);

    /// <summary>An independent authoritative server driven only through the lossy loopback channel.</summary>
    private sealed class FaultServer
    {
        public const int SnapshotSize = 40;

        private readonly FakeCollision _collision;
        private readonly List<PendingCommand> _pending = [];
        private readonly Dictionary<uint, PendingCommand> _received = [];
        private readonly uint _rejectedSequence;
        private int _nextPending;
        private uint _nextSequence = 1;
        private uint _appliedSequence;
        private MovementComponent _movement;
        private int _holdUntilTick = -1;
        private bool _rejectedSent;

        public FaultServer(Position start, FakeCollision collision, uint rejectedSequence)
        {
            Position = start;
            _collision = collision;
            _rejectedSequence = rejectedSequence;
            _movement = PredictedPlayerState.At(start).Movement;
        }

        public Position Position { get; private set; }

        public int TickCount { get; private set; }

        public bool HoldingSnapshots => TickCount <= _holdUntilTick;

        public bool ProcessedThrough(uint sequence) => _appliedSequence >= sequence;

        public void Receive(PendingCommand command)
        {
            _received[command.Sequence] = command;

            if (command.Sequence == _rejectedSequence && !_rejectedSent)
            {
                _rejectedSent = true;
                _rejected = command;
                RejectedPending = true;
            }

            ProcessAvailable();
        }

        public void Tick()
        {
            MovementStepResult step = MovementKernel.Advance(Position, _movement, Rules);
            Position = step.Position;
            _movement = step.Movement;

            if (!_movement.Moving)
            {
                while (_nextPending < _pending.Count)
                {
                    PendingCommand command = _pending[_nextPending];
                    _nextPending++;

                    if (command.Kind != ClientCommandKind.Move)
                    {
                        continue;
                    }

                    if (command.Sequence == _rejectedSequence)
                    {
                        // The rejected command consumes its sequence but never moves the entity; the
                        // client learns it was refused from the rejection fact and replays without it.
                        _appliedSequence = command.Sequence;
                        _holdUntilTick = TickCount + SnapshotHoldTicks;
                        continue;
                    }

                    MovementStartResult start = MovementKernel.Start(
                        Position,
                        _movement,
                        command.Direction,
                        command.Mode,
                        _collision,
                        Rules);

                    _appliedSequence = command.Sequence;

                    if (start.Started)
                    {
                        Position = start.Position;
                        _movement = start.Movement;
                    }

                    break;
                }
            }

            TickCount++;
        }

        public byte[] CaptureSnapshot()
        {
            var payload = new byte[SnapshotSize];
            BinaryPrimitives.WriteUInt64LittleEndian(payload, (ulong)TickCount);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8), _appliedSequence);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(12), Position.Tile.X);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(16), Position.Tile.Y);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(20), Position.World.X);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(24), Position.World.Y);
            payload[28] = (byte)Position.Facing;
            payload[29] = _movement.Moving ? (byte)1 : (byte)0;
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(30), _movement.Target.X);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(34), _movement.Target.Y);
            payload[38] = (byte)_movement.Direction;
            payload[39] = (byte)(_movement.Mode == MovementMode.Run ? MovementPace.Run : MovementPace.Walk);
            return payload;
        }

        public bool RejectedPending { get; private set; }

        public PendingCommand? TakeRejected()
        {
            if (!RejectedPending)
            {
                return null;
            }

            RejectedPending = false;
            return _rejected;
        }

        private PendingCommand _rejected;

        private void ProcessAvailable()
        {
            while (_received.Remove(_nextSequence, out PendingCommand command))
            {
                _pending.Add(command);
                _nextSequence++;
            }
        }
    }
}
