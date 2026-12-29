using CryBits.Contracts.Commands;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Server.Metrics;
using CryBits.Server.Options;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Tests.Ticking;
using CryBits.Simulation.Game;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Tests.Sessions.Commands;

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
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder, IngressTestKit.Transitional);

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

        Assert.Equal(expected, decoder.Frames.Select(frame => (frame.SessionId, frame.Sequence)).ToArray());
    }

    [Fact]
    public async Task Drain_VisitsSessionsInAscendingIdentityOrderWhateverTheRegistryOrder()
    {
        var queue = new SessionCommandQueue(16);
        var highId = new SessionId(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"));
        var lowId = new SessionId(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var high = await IngressTestKit.CreateActiveSessionAsync(queue, sessionId: highId);
        var low = await IngressTestKit.CreateActiveSessionAsync(queue, sessionId: lowId);
        var manager = new TestSessionManager();

        // The live registry is deliberately non-monotonic.
        manager.Live.Add(high);
        manager.Live.Add(low);

        var decoder = new RecordingCommandDecoder();
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder, IngressTestKit.Transitional);

        queue.TryEnqueue(IngressTestKit.Command(high.Id, 1));
        queue.TryEnqueue(IngressTestKit.Command(low.Id, 1));

        ingress.Drain(Tick.Zero);

        Assert.Equal([low.Id, high.Id], [.. decoder.Frames.Select(frame => frame.SessionId)]);
    }

    [Fact]
    public async Task ZoneIndexIsBuiltOncePerZonePerTick()
    {
        var queue = new SessionCommandQueue(32);
        var manager = new TestSessionManager();
        var decoder = new RecordingCommandDecoder();
        var zoneA = IngressTestKit.NewZone();
        var zoneB = TickTestKit.NewZone(TickTestKit.ZoneB);

        foreach (var zone in new[] { zoneA, zoneB })
        {
            zone.World.Create(IngressTestKit.PlayerKey);
        }

        // Four sessions alternate zones in identity order, which is the pattern that rebuilt per session.
        for (var index = 0; index < 4; index++)
        {
            var zone = index % 2 == 0 ? zoneA : zoneB;
            var record = TestData.Character();
            record = record.WithState(
                record.State with
                {
                    Zone = zone.Id,
                },
                record.ContentRevision,
                record.UpdatedAt,
                record.LastSeenAt
            );

            var actor = await IngressTestKit.CreateActiveSessionAsync(
                queue,
                zone: zone.Id,
                sessionId: new SessionId(new Guid($"00000000-0000-0000-0000-{index + 1:D12}")),
                record: record
            );
            manager.Live.Add(actor);
            queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));
        }

        var ingress = NewIngress(
            queue,
            manager,
            [IngressTestKit.NewPlan(zoneA), IngressTestKit.NewPlan(zoneB)],
            decoder,
            IngressTestKit.Transitional
        );

        ingress.Drain(Tick.Zero);

        Assert.Equal(4, decoder.Frames.Count);
        Assert.Equal(2, ingress.ZoneIndexBuilds);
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
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder, IngressTestKit.Transitional);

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
            new SessionTimeoutOptions(),
            8
        );

        blocking.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var ingress = NewIngress(blocking, manager, [], new RecordingCommandDecoder(), IngressTestKit.Transitional);

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.ClosedSessions);
        Assert.NotEqual(SessionCloseReason.None, actor.AbortReason);
        Assert.Equal(0, blocking.Count);
    }

    [Fact]
    public void WhatALeavingSessionStillSentIsDroppedWithoutAWarning()
    {
        var queue = new SessionCommandQueue(1);
        var actor = new SessionActor(
            new SessionId(Guid.CreateVersion7()),
            new FakeServerClock(),
            new SessionFrames(new RecordingTransport()),
            new RecordingDrainSteps(),
            queue,
            new FakeEntryGate(),
            new SessionTimeoutOptions(),
            8
        );
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));
        actor.RequestAbort(SessionCloseReason.ServerShutdown);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var logger = new WarningLogger();
        var ingress = NewIngress(
            queue,
            manager,
            [],
            new RecordingCommandDecoder(),
            IngressTestKit.Transitional,
            logger: logger
        );

        _ = ingress.Drain(Tick.Zero);

        Assert.Empty(logger.Warnings);
        Assert.Equal(SessionCloseReason.ServerShutdown, actor.AbortReason);
        Assert.Equal(0, queue.Count);
    }

    private sealed class WarningLogger : ILogger<ServerIngress>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (logLevel >= LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }

    [Fact]
    public async Task CommandsForAnObservedZoneThatIsNotSimulatedCloseTheSession()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var ingress = NewIngress(queue, manager, [], new RecordingCommandDecoder(), IngressTestKit.Transitional);

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.ClosedSessions);
        Assert.Equal(SessionCloseReason.InternalError, actor.AbortReason);

        // The command it produced is dropped with the session, not left for a later tick.
        Assert.Equal(0, queue.Count);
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
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder, IngressTestKit.Transitional);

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
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder, IngressTestKit.Transitional);

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.DecodeFailures);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task ADeclaredNonCommandMessageOnTheCommandChannelIsRejectedByDefault()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var decoder = new RecordingCommandDecoder();
        var rejections = new RecordingRejectionSink();
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);

        var ingress = new ServerIngress(
            queue,
            manager,
            new ZoneTickRegistry([IngressTestKit.NewPlan(zone)]),
            decoder,
            rejections,
            ThirtyHertz
        );

        // ProtocolError is declared on the control channel; wrapping it in a command frame must not turn
        // it into a game command.
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Rejected);
        Assert.Empty(decoder.Frames);
        Assert.Equal(CommandRejectionReason.InvalidMessage, Assert.Single(rejections.Rejections).Reason);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task AFrameOnTheWrongTransportChannelIsRejected()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var decoder = new RecordingCommandDecoder();
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder, IngressTestKit.Transitional);
        var frame = IngressTestKit.FrameBytes(1, channel: MessageChannel.Control);

        queue.TryEnqueue(new SessionCommand(actor.Id, ChannelKind.Commands, 1, frame));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Rejected);
        Assert.Empty(decoder.Frames);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task AnOversizedPayloadIsRejectedBeforeDecoding()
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
            new ServerIngressOptions { RequireDeclaredCommandChannel = false, MaxPayloadBytes = 8 }
        );

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Rejected);
        Assert.Equal(0, result.DecodeFailures);
        Assert.Empty(decoder.Frames);
    }

    [Fact]
    public async Task ADecoderValidationFailureBecomesItsStableRejectionReason()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var rejections = new RecordingRejectionSink();
        var decoder = new RecordingCommandDecoder
        {
            ThrowOnDecode = _ => new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                "The slot is outside the inventory."
            ),
        };
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(
            queue,
            manager,
            [IngressTestKit.NewPlan(zone)],
            decoder,
            IngressTestKit.Transitional,
            rejections
        );

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Rejected);
        Assert.Equal(0, result.DecodeFailures);
        Assert.Equal(CommandRejectionReason.OutOfRange, Assert.Single(rejections.Rejections).Reason);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task A_move_that_cannot_name_the_actor_after_a_zone_ack_is_dropped_silently()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var rejections = new RecordingRejectionSink();
        var decoder = new RecordingCommandDecoder
        {
            ThrowOnDecode = _ => new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The acting entity alias belongs to the zone the session left."
            ),
        };
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder, null, rejections);

        // The client already acknowledged the new zone's snapshot, yet a packet sent before the warp
        // still arrives on the commands channel.
        Assert.True(actor.Observer.AcknowledgeSnapshot(4));
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1, IngressTestKit.FrameBytes(1, MessageIds.Move)));

        var result = ingress.Drain(Tick.Zero);

        Assert.Empty(rejections.Rejections);
        Assert.Equal(0, result.Accepted);
        Assert.Equal(0, result.DecodeFailures);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task An_action_that_cannot_name_the_actor_after_a_zone_ack_is_still_refused()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var rejections = new RecordingRejectionSink();
        var decoder = new RecordingCommandDecoder
        {
            ThrowOnDecode = _ => new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The acting entity alias is not this session's character."
            ),
        };
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder, null, rejections);

        Assert.True(actor.Observer.AcknowledgeSnapshot(4));
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1, IngressTestKit.FrameBytes(1, MessageIds.ModuleCommand)));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Rejected);
        Assert.Equal(CommandRejectionReason.Unauthorized, Assert.Single(rejections.Rejections).Reason);
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task A_command_over_its_own_limit_is_refused()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var rejections = new RecordingRejectionSink();
        var decoder = new RecordingCommandDecoder { Policy = new CommandPolicy(1, 1, false) };
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(queue, manager, [IngressTestKit.NewPlan(zone)], decoder, null, rejections);

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1, IngressTestKit.FrameBytes(1, MessageIds.ModuleCommand)));
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 2, IngressTestKit.FrameBytes(2, MessageIds.ModuleCommand)));
        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Accepted);
        Assert.Equal(CommandRejectionReason.RateLimited, Assert.Single(rejections.Rejections).Reason);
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
                RequireDeclaredCommandChannel = false,
                CommandsPerSecond = 30,
                BurstCapacity = 1,
                MaxCommandsPerSessionPerTick = 8,
            }
        );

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
                RequireDeclaredCommandChannel = false,
                CommandsPerSecond = 30,
                BurstCapacity = 1,
                MaxCommandsPerSessionPerTick = 8,
            }
        );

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

        actor.TryEnqueue(
            SessionMessage.CommandPayload.CopyOf(ChannelKind.Commands, IngressTestKit.FrameBytes(1).ToArray())
        );
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, queue.Count);
        Assert.Equal(0ul, zone.World.Revision);
        Assert.Equal(hashBefore, ZoneStateHash.Compute(zone));
        Assert.Equal(SessionState.Active, actor.State);
    }

    [Fact]
    public async Task DrainAloneLeavesTheWorldAndItsHashUntouched()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        manager.Live.Add(actor);
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var plan = IngressTestKit.NewPlan(zone);
        var hashBefore = ZoneStateHash.Compute(zone);
        var ingress = NewIngress(queue, manager, [plan], new RecordingCommandDecoder(), IngressTestKit.Transitional);

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(1, result.Accepted);
        Assert.Single(plan.Boundary.Commands.Get<TickProbe>().ToArray());
        Assert.Equal(0ul, zone.World.Revision);
        Assert.Equal(hashBefore, ZoneStateHash.Compute(zone));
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
            new ServerIngressOptions
            {
                RequireDeclaredCommandChannel = false,
                MaxCommandsPerSessionPerTick = 2,
                CommandsPerSecond = 120,
                BurstCapacity = 60,
            },
            metrics
        );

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
        var ingress = NewIngress(
            queue,
            manager,
            [IngressTestKit.NewPlan(zone)],
            new RecordingCommandDecoder(),
            IngressTestKit.Transitional
        );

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
                RequireDeclaredCommandChannel = false,
                MaxCommandsPerSessionPerTick = 1,
                MaxSaturatedTicks = 2,
                CommandsPerSecond = 1000,
                BurstCapacity = 1000,
            }
        );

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

    [Fact]
    public async Task CommandsOfASessionRemovedAfterADrainArePurged()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var manager = new TestSessionManager();
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);
        var ingress = NewIngress(
            queue,
            manager,
            [IngressTestKit.NewPlan(zone)],
            new RecordingCommandDecoder(),
            IngressTestKit.Transitional
        );

        // First drain sees the session and accepts its command.
        manager.Live.Add(actor);
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));
        ingress.Drain(Tick.Zero);

        // It disconnects, then its next command is queued before the following drain.
        manager.Live.Remove(actor);
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 2));

        var result = ingress.Drain(Tick.Zero.Next);

        Assert.Equal(0, result.Accepted);
        Assert.Equal(0, queue.Count);
        Assert.Empty(queue.QueuedSessions);
    }

    [Fact]
    public async Task CommandsOfASessionThatWasNeverDrainedArePurged()
    {
        var queue = new SessionCommandQueue(16);
        var actor = await IngressTestKit.CreateActiveSessionAsync(queue);
        var zone = IngressTestKit.NewZone();
        zone.World.Create(IngressTestKit.PlayerKey);

        // The actor never enters the manager, so ingress has no live session and no state entry for it.
        var manager = new TestSessionManager();
        var ingress = NewIngress(
            queue,
            manager,
            [IngressTestKit.NewPlan(zone)],
            new RecordingCommandDecoder(),
            IngressTestKit.Transitional
        );

        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 1));
        queue.TryEnqueue(IngressTestKit.Command(actor.Id, 2));

        var result = ingress.Drain(Tick.Zero);

        Assert.Equal(0, result.Accepted);
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void SessionCommandQueue_RefusesBeyondCapacity()
    {
        var queue = new SessionCommandQueue(2);
        var session = new SessionId(Guid.CreateVersion7());

        Assert.True(queue.TryEnqueue(IngressTestKit.Command(session, 1)));
        Assert.True(queue.TryEnqueue(IngressTestKit.Command(session, 2)));
        Assert.False(queue.TryEnqueue(IngressTestKit.Command(session, 3)));
        Assert.Equal(0, queue.Remove(new SessionId(Guid.CreateVersion7())));
        Assert.Equal(2, queue.Remove(session));
        Assert.Equal(0, queue.Count);
        Assert.Empty(queue.QueuedSessions);
    }

    private static ServerIngress NewIngress(
        ISessionCommandSource source,
        ISessionManager sessions,
        IReadOnlyList<ZoneTickPlan> plans,
        ICommandMessageDecoder decoder,
        ServerIngressOptions? options = null,
        ICommandRejectionSink? rejections = null,
        ILogger<ServerIngress>? logger = null
    ) =>
        new(
            source,
            sessions,
            new ZoneTickRegistry(plans),
            decoder,
            rejections ?? new RecordingRejectionSink(),
            ThirtyHertz,
            options,
            logger: logger
        );
}
