using CryBits.Networking.Abstractions;
using CryBits.Server.Sessions;

namespace CryBits.Server.Tests.Sessions;

/// <summary>Verifies manager ownership of accept, receive, timeout, and shutdown behavior.</summary>
public sealed class SessionManagerTests
{
    [Fact]
    public async Task Accept_enqueues_transport_accepted_and_advances_the_session()
    {
        var clock = new FakeServerClock();
        var factory = new TestSessionActorFactory(clock);
        var manager = new SessionManager(factory, 4, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();
        var channel = new FakeSessionChannel();

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(channel);

            await Wait.UntilAsync(() => factory.Created.Count == 1, "the session to be accepted");
            await Wait.UntilAsync(
                () => factory.Created[0].State == SessionState.Authenticating,
                "TransportAccepted to advance the session");

            Assert.Equal(1, manager.Count);
            Assert.Same(factory.Created[0], manager.Sessions.Single());
            Assert.True(manager.TryGet(factory.Created[0].Id, out _));
            Assert.True(manager.TryGetFrames(factory.Created[0].Id, out var frames));
            Assert.Same(factory.Created[0].Frames, frames);
        }
        finally
        {
            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Session_over_capacity_is_refused_and_closed()
    {
        var clock = new FakeServerClock();
        var factory = new TestSessionActorFactory(clock);
        var manager = new SessionManager(factory, 1, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();
        var first = new FakeSessionChannel();
        var second = new FakeSessionChannel();

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(first);
            await Wait.UntilAsync(() => manager.Count == 1, "the first session");

            listener.Enqueue(second);
            await Wait.UntilAsync(() => second.CloseCount > 0, "the second session to be refused");

            Assert.Equal(1, manager.Count);
            Assert.Equal(TransportCloseReason.Normal, second.CloseReason);
        }
        finally
        {
            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Duplicate_session_identity_is_refused_and_closed()
    {
        var clock = new FakeServerClock();
        var factory = new TestSessionActorFactory(clock);
        var manager = new SessionManager(factory, 4, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();
        var id = new SessionId(Guid.CreateVersion7());
        var first = new FakeSessionChannel(id);
        var duplicate = new FakeSessionChannel(id);

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(first);
            await Wait.UntilAsync(() => manager.Count == 1, "the first session");

            listener.Enqueue(duplicate);
            await Wait.UntilAsync(() => duplicate.CloseCount > 0, "the duplicate to be refused");

            Assert.Equal(1, manager.Count);
        }
        finally
        {
            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Receive_failure_drains_the_session_and_removes_the_entry()
    {
        var clock = new FakeServerClock();
        var drain = new RecordingDrainSteps();
        var factory = new TestSessionActorFactory(clock, drain);
        var manager = new SessionManager(factory, 4, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();
        var channel = new FakeSessionChannel();

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(channel);
            await Wait.UntilAsync(() => manager.Count == 1, "the session to be accepted");

            channel.Fail();
            await Wait.UntilAsync(() => manager.Count == 0, "the closed session to be removed");

            var actor = factory.Created.Single();
            Assert.Equal(SessionState.Closed, actor.State);
            Assert.Equal(SessionCloseReason.TransportClosed, actor.CloseReason);
            Assert.True(actor.HasDisconnected);
            Assert.Equal(["stop", "enqueue", "release", "party", "trade"], drain.Steps);
            Assert.False(manager.TryGet(actor.Id, out _));
            Assert.False(manager.TryGetFrames(actor.Id, out _));
        }
        finally
        {
            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Stop_ingress_drains_every_session_and_closes_once()
    {
        var clock = new FakeServerClock();
        var factory = new TestSessionActorFactory(clock);
        var manager = new SessionManager(factory, 4, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();
        var channel = new FakeSessionChannel();

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(channel);
            await Wait.UntilAsync(() => manager.Count == 1, "the session to be accepted");

            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            var actor = factory.Created.Single();
            Assert.Equal(SessionState.Closed, actor.State);
            Assert.Equal(SessionCloseReason.ServerShutdown, actor.CloseReason);
            Assert.Equal(1, channel.CloseCount);
            Assert.Empty(manager.Sessions);
        }
        finally
        {
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Manager_poll_closes_an_expired_session_with_the_server_clock()
    {
        var clock = new FakeServerClock();
        var drain = new RecordingDrainSteps();
        var factory = new TestSessionActorFactory(clock, drain, authenticatingTimeout: 1_000);
        var manager = new SessionManager(factory, 4, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();
        var channel = new FakeSessionChannel();

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(channel);
            await Wait.UntilAsync(() => manager.Count == 1, "the session to be accepted");
            await Wait.UntilAsync(
                () => factory.Created[0].State == SessionState.Authenticating,
                "the session to reach Authenticating");

            clock.Advance(2_000);
            await manager.PollTimeoutsAsync(TestContext.Current.CancellationToken);

            await Wait.UntilAsync(() => manager.Count == 0, "the expired session to close");
            Assert.Equal(SessionCloseReason.Timeout, factory.Created[0].CloseReason);
            Assert.Equal(["stop", "enqueue", "release", "party", "trade"], drain.Steps);
        }
        finally
        {
            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Stop_accepting_does_not_wait_for_a_blocked_timeout_drain()
    {
        var clock = new FakeServerClock();
        var drain = new BlockingDrainSteps();
        var factory = new TestSessionActorFactory(clock, drain, authenticatingTimeout: 1_000);
        var manager = new SessionManager(factory, 4, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();
        var channel = new FakeSessionChannel();

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(channel);
            await Wait.UntilAsync(() => manager.Count == 1, "the session to be accepted");
            await Wait.UntilAsync(
                () => factory.Created[0].State == SessionState.Authenticating,
                "the session to reach Authenticating");

            clock.Advance(2_000);
            await drain.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // The old behavior awaited the supervisor here, which is parked inside the timeout drain.
            await manager.StopAcceptingAsync().AsTask().WaitAsync(
                TimeSpan.FromSeconds(2),
                TestContext.Current.CancellationToken);

            await manager.StopIngressAsync(
                    TimeSpan.FromMilliseconds(100),
                    TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

            await Wait.UntilAsync(() => manager.Count == 0, "the timeout drain to finish");
            Assert.True(drain.StepCancelled);
            Assert.Equal(SessionState.Closed, factory.Created[0].State);
        }
        finally
        {
            await manager.StopAcceptingAsync().AsTask().WaitAsync(
                TimeSpan.FromSeconds(2),
                TestContext.Current.CancellationToken);
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Shutdown_deadline_cancels_an_existing_drain()
    {
        var clock = new FakeServerClock();
        var drain = new BlockingDrainSteps();
        var factory = new TestSessionActorFactory(clock, drain);
        var manager = new SessionManager(factory, 4, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();
        var channel = new FakeSessionChannel();

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(channel);
            await Wait.UntilAsync(() => manager.Count == 1, "the session to be accepted");

            var actor = factory.Created.Single();
            var existingDrain = actor
                .DrainAsync(SessionCloseReason.ClientRequest, CancellationToken.None)
                .AsTask();
            await drain.Started.Task.WaitAsync(TestContext.Current.CancellationToken);

            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(
                TimeSpan.FromMilliseconds(100),
                TestContext.Current.CancellationToken);

            await existingDrain.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.True(drain.StepCancelled);
            Assert.Equal(SessionState.Closed, actor.State);
            Assert.Equal(1, channel.CloseCount);
        }
        finally
        {
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Process_loop_fault_is_recorded_and_the_session_is_drained()
    {
        var clock = new FakeServerClock();
        var drain = new RecordingDrainSteps();
        var factory = new TestSessionActorFactory(clock, drain, gate: new ThrowingEntryGate());
        var manager = new SessionManager(factory, 4, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();
        var channel = new FakeSessionChannel();

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(channel);
            await Wait.UntilAsync(() => manager.Count == 1, "the session to be accepted");
            await Wait.UntilAsync(
                () => factory.Created[0].State == SessionState.Authenticating,
                "the session to reach Authenticating");

            var actor = factory.Created.Single();
            actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
            actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(Guid.CreateVersion7()));
            actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
            actor.TryEnqueue(new SessionMessage.CharacterSelected(Guid.CreateVersion7()));
            actor.TryEnqueue(new SessionMessage.ContentLoaded());
            actor.TryEnqueue(new SessionMessage.ZoneReadyReceived(
                new CryBits.Networking.Messages.ZoneReady(TestActorFactory.ZoneA, Guid.CreateVersion7())));

            await Wait.UntilAsync(() => manager.Count == 0, "the faulted session to be removed");

            Assert.True(actor.IsFaulted);
            Assert.Equal(1, manager.FaultedSessions);
            Assert.Equal(["stop", "enqueue", "release", "party", "trade"], drain.Steps);
        }
        finally
        {
            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Polling_timeouts_runs_sessions_concurrently()
    {
        var clock = new FakeServerClock();
        var peerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var drains = new List<CoordinatedDrainSteps>();
        var factory = new TestSessionActorFactory(
            clock,
            authenticatingTimeout: 1_000,
            drainFactory: index =>
            {
                var drain = new CoordinatedDrainSteps(peerStarted, waitsForPeer: index == 0);
                drains.Add(drain);
                return drain;
            });
        var manager = new SessionManager(
            factory,
            4,
            clock,
            pollInterval: TimeSpan.FromHours(1));
        var listener = new ScriptedTransportListener();

        try
        {
            _ = manager.RunAsync(listener, TestContext.Current.CancellationToken);
            listener.Enqueue(new FakeSessionChannel());
            listener.Enqueue(new FakeSessionChannel());
            await Wait.UntilAsync(() => manager.Count == 2, "two accepted sessions");
            await Wait.UntilAsync(
                () => factory.Created.All(actor => actor.State == SessionState.Authenticating),
                "both sessions to reach Authenticating");

            clock.Advance(2_000);
            await manager
                .PollTimeoutsAsync(TestContext.Current.CancellationToken)
                .AsTask()
                .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Equal(2, drains.Count);
            Assert.True(drains[0].ObservedPeer, "the first session's drain was serialized behind the second");
            Assert.All(factory.Created, actor => Assert.Equal(SessionState.Closed, actor.State));
        }
        finally
        {
            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Accept_fault_is_reported_as_unhealthy()
    {
        var clock = new FakeServerClock();
        var factory = new TestSessionActorFactory(clock);
        var manager = new SessionManager(factory, 4, clock, pollInterval: TimeSpan.FromMilliseconds(20));
        var listener = new ScriptedTransportListener();

        listener.Fault(TransportException.Closed(TransportCloseReason.Normal));

        try
        {
            await manager.RunAsync(listener, TestContext.Current.CancellationToken);

            Assert.True(manager.HasFaulted);
        }
        finally
        {
            await manager.StopAcceptingAsync();
        }
    }
}
