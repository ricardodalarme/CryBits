using CryBits.Core.Time;
using CryBits.Net.Abstractions;
using CryBits.Server.Ingress;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Scheduling;

namespace CryBits.Server.Tests.Ingress;

public sealed class ServerIngressTests
{
    private static readonly TickRate ThirtyHertz = new(30);

    [Fact]
    public async Task Drain_OrdersCommandsBySessionThenSequence()
    {
        var queue = new SessionCommandQueue(64);
        var first = await IngressTestKit.CreateActiveSessionAsync(queue);
        var second = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.AddRange([first, second]);
        var decoder = new RecordingCommandDecoder();
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder);

        queue.TryEnqueue(IngressTestKit.Command(first.Id, 1));
        queue.TryEnqueue(IngressTestKit.Command(second.Id, 1));
        queue.TryEnqueue(IngressTestKit.Command(first.Id, 2));
        queue.TryEnqueue(IngressTestKit.Command(second.Id, 2));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(4, result.Accepted);
        Assert.Equal(0, result.Rejected);

        var expected = new[] { first, second }
            .OrderBy(actor => actor.Id.Value)
            .SelectMany(actor => new[] { 1u, 2u }.Select(sequence => (actor.Id, sequence)))
            .ToArray();

        Assert.Equal(
            expected,
            decoder.Frames.Select(frame => (frame.SessionId, frame.Sequence)).ToArray());
    }

    [Fact]
    public async Task DuplicateAndRegressedSequencesAreRejected()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var decoder = new RecordingCommandDecoder();
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder);

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 2));
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 2));
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Accepted);
        Assert.Equal(2, result.Rejected);
        Assert.Single(decoder.Frames);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public void SessionOutsideTheActiveStateIsClosed()
    {
        var blocking = new SessionCommandQueue(1);
        var actor = new SessionActor(
            new SessionId(Guid.CreateVersion7()),
            new FakeServerClock(),
            new SessionFrames(new RecordingTransport()),
            new RecordingDrainSteps(),
            blocking,
            new FakeEntryGate(),
            new CryBits.Server.Options.SessionTimeoutOptions(),
            8);

        blocking.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var ingress = NewIngress(blocking, manager, [], new RecordingCommandDecoder());

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.ClosedSessions);
        Assert.NotEqual(SessionCloseReason.None, actor.AbortReason);
        Assert.Equal(0, blocking.Count);
    }

    [Fact]
    public async Task FrameDecodeFailureIsRejectedWithoutClosingTheSession()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var decoder = new RecordingCommandDecoder();
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder);

        queue.TryEnqueue(new SessionCommand(actor.Id, ChannelKind.Commands, 1, new byte[] { 1, 2, 3 }));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.DecodeFailures);
        Assert.Equal(1, result.Rejected);
        Assert.Empty(decoder.Frames);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task UnknownMessageIsCountedAsADecodeFailure()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var decoder = new RecordingCommandDecoder { Result = CommandDecodeStatus.UnknownMessage };
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder);

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.DecodeFailures);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task RateLimitRejectsCommandsBeyondTheBudget()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var decoder = new RecordingCommandDecoder();
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);

        var ingress = new ServerIngress(
            queue,
            manager,
            new ZoneTickRegistry([IngressTestKit.NewPlan(zone)]),
            decoder,
            new RecordingRejectionSink(),
            ThirtyHertz,
            new ServerIngressOptions
            {
                CommandsPerSecond = 30,
                BurstCapacity = 1,
                MaxCommandsPerSessionPerTick = 8,
            });

        for (uint sequence = 1; sequence <= 5; sequence++)
        {
            queue.TryEnqueue(IngressTestKit.Command(actor.Id, sequence));
        }

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Accepted);
        Assert.Equal(4, result.Rejected);
    }

    [Fact]
    public async Task RejectionsNameTheirStableReason()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var rejections = new RecordingRejectionSink();
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);

        var ingress = new ServerIngress(
            queue,
            manager,
            new ZoneTickRegistry([IngressTestKit.NewPlan(zone)]),
            new RecordingCommandDecoder(),
            rejections,
            ThirtyHertz,
            new ServerIngressOptions
            {
                CommandsPerSecond = 30,
                BurstCapacity = 1,
                MaxCommandsPerSessionPerTick = 8,
            });

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 2));

        ingress.Drain(Tick.Zero);

        var rejection = Assert.Single(rejections.Rejections);
        Assert.Equal(CommandRejectionReason.RateLimited, rejection.Reason);
        Assert.Equal(2u, rejection.Sequence);
        Assert.Equal(Tick.Zero, rejection.Tick);
    }

    [Fact]
    public async Task CallbackEnqueueNeverMutatesTheWorld()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var hashBefore = ZoneStateHash.Compute(zone);

        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Commands, IngressTestKit.FrameBytes(1).ToArray()));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, queue.Count);
        Assert.Equal(0ul, zone.World.Revision);
        Assert.Equal(hashBefore, ZoneStateHash.Compute(zone));
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task BacklogMetricReportsTheRemainingQueue()
    {
        var queue = new SessionCommandQueue(64);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        using var metrics = new IngressMetrics();

        var ingress = new ServerIngress(
            queue,
            manager,
            new ZoneTickRegistry([IngressTestKit.NewPlan(zone)]),
            new RecordingCommandDecoder(),
            new RecordingRejectionSink(),
            ThirtyHertz,
            new ServerIngressOptions { MaxCommandsPerSessionPerTick = 2, CommandsPerSecond = 120, BurstCapacity = 60 },
            metrics);

        for (uint sequence = 1; sequence <= 5; sequence++)
        {
            queue.TryEnqueue(IngressTestKit.Command(actor.Id, sequence));
        }

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(2, result.Accepted);
        Assert.Equal(3, result.Backlog);
        Assert.Equal(3, metrics.Backlog);
        Assert.Equal(2, metrics.AcceptedCount);
    }

    [Fact]
    public async Task CommandsWhoseCharacterIsNotInTheZoneAreRejected()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var zone = IngressTestKit.NewZone();
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], new RecordingCommandDecoder());

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Rejected);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task AnOverloadedSessionIsClosedAfterConsecutiveSaturatedTicks()
    {
        var queue = new SessionCommandQueue(64);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);

        var ingress = new ServerIngress(
            queue,
            manager,
            new ZoneTickRegistry([IngressTestKit.NewPlan(zone)]),
            new RecordingCommandDecoder(),
            new RecordingRejectionSink(),
            ThirtyHertz,
            new ServerIngressOptions
            {
                MaxCommandsPerSessionPerTick = 1,
                MaxSaturatedTicks = 2,
                CommandsPerSecond = 1000,
                BurstCapacity = 1000,
            });

        for (uint sequence = 1; sequence <= 8; sequence++)
        {
            queue.TryEnqueue(IngressTestKit.Command(actor.Id, sequence));
        }

        var first = ingress.Drain(Tick.Zero);
        var second = ingress.Drain(Tick.Zero.Next);

        Assert.Equal(0, first.ClosedSessions);
        Assert.Equal(1, second.ClosedSessions);
        Assert.NotEqual(SessionCloseReason.None, actor.AbortReason);
        Assert.Equal(0, queue.Count);
    }

    private static ServerIngress NewIngress(
        ISessionCommandSource source,
        ISessionManager sessions,
        IReadOnlyList<ZoneTickPlan> plans,
        ICommandMessageDecoder decoder) =>
        new(
            source,
            sessions,
            new ZoneTickRegistry(plans),
            decoder,
            new RecordingRejectionSink(),
            ThirtyHertz);
}
