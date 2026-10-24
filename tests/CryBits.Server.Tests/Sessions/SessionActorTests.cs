using CryBits.Core.Ids;
using CryBits.Net.Abstractions;
using CryBits.Protocol.Messages;
using CryBits.Server.Sessions;
using WireProtocolError = CryBits.Protocol.Messages.ProtocolError;

namespace CryBits.Server.Tests.Sessions;

/// <summary>Verifies the session actor lifecycle, backpressure, and close-once rules.</summary>
public sealed class SessionActorTests
{
    [Fact]
    public async Task Happy_path_reaches_active_and_enters_the_zone()
    {
        var clock = new FakeServerClock();
        var transport = new RecordingTransport();
        var gate = new FakeEntryGate();
        gate.Baselines.Add(TestActorFactory.ZoneA);
        var actor = TestActorFactory.Create(clock, transport, gate: gate);

        await ActivateAsync(actor);

        Assert.Equal(SessionState.Active, actor.State);
        Assert.Equal(new ZoneId(TestActorFactory.ZoneA), actor.Observer.Zone);
        Assert.Empty(transport.Closes);
    }

    [Fact]
    public async Task Illegal_transition_sends_one_protocol_error_and_closes_once()
    {
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport);
        var disconnects = 0;
        actor.Disconnected += (_, _) => disconnects++;

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Single(transport.Sent);
        Assert.Equal(ChannelKind.Control, transport.Sent[0].Channel);
        Assert.Single(transport.Closes);
        Assert.Equal(1, disconnects);
        Assert.Equal(SessionCloseReason.ProtocolViolation, actor.CloseReason);
    }

    [Fact]
    public async Task Authentication_failure_closes_with_auth_reason()
    {
        var actor = TestActorFactory.Create();

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
        actor.TryEnqueue(new SessionMessage.AuthenticationFailed("auth.invalid_credentials"));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.AuthenticationRejected, actor.CloseReason);
    }

    [Fact]
    public async Task Duplicate_disconnect_fires_once_and_closes_transport_once()
    {
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport);
        var disconnects = 0;
        actor.Disconnected += (_, _) => disconnects++;
        await ActivateAsync(actor);

        actor.TryEnqueue(new SessionMessage.Disconnect(SessionCloseReason.ClientRequest));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        await actor.DrainAsync(SessionCloseReason.ServerShutdown, TestContext.Current.CancellationToken);

        Assert.False(actor.TryEnqueue(new SessionMessage.Disconnect(SessionCloseReason.ClientRequest)));
        Assert.False(actor.TryEnqueue(new SessionMessage.TransportClosed(SessionCloseReason.TransportClosed)));

        Assert.Equal(1, disconnects);
        Assert.Single(transport.Closes);
    }

    [Fact]
    public async Task Timeout_uses_the_injected_clock_and_drains()
    {
        var clock = new FakeServerClock();
        var drain = new RecordingDrainSteps();
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(clock, transport, drain, authenticatingTimeout: 500);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Authenticating, actor.State);

        await actor.PollTimeoutAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Authenticating, actor.State);

        clock.Advance(600);
        await actor.PollTimeoutAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.Timeout, actor.CloseReason);
        Assert.Equal(["stop", "flush", "release", "party", "trade"], drain.Steps);
    }

    [Fact]
    public void Full_inbox_reports_backpressure_instead_of_dropping()
    {
        var actor = TestActorFactory.Create(capacity: 2);

        Assert.True(actor.TryEnqueue(new SessionMessage.TransportAccepted()));
        Assert.True(actor.TryEnqueue(new SessionMessage.ClientHelloReceived(default!)));

        Assert.False(actor.TryEnqueue(new SessionMessage.TransportAccepted()));
        Assert.Equal(2, actor.InboxCount);
    }

    [Fact]
    public async Task Callbacks_do_not_mutate_world_state_before_the_actor_processes_them()
    {
        var drain = new RecordingDrainSteps();
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport, drain: drain);

        Assert.True(actor.TryEnqueue(new SessionMessage.TransportAccepted()));
        Assert.True(actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Commands, new byte[] { 1, 2, 3 })));

        Assert.Equal(SessionState.Connecting, actor.State);
        Assert.Empty(drain.Steps);
        Assert.Empty(transport.Sent);
        Assert.Empty(transport.Closes);
    }

    [Fact]
    public async Task Command_before_active_is_a_local_invariant_failure_without_a_protocol_reply()
    {
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport);
        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Commands, new byte[] { 1 }));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.NotReady, actor.CloseReason);
        Assert.Empty(transport.Sent);
        Assert.Single(transport.Closes);
    }

    [Fact]
    public async Task Zone_entry_without_a_baseline_is_refused_locally()
    {
        var gate = new FakeEntryGate { IsContentReady = true };
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(gate: gate, transport: transport);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
        actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(Guid.CreateVersion7()));
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        actor.TryEnqueue(new SessionMessage.CharacterSelected(Guid.CreateVersion7()));
        actor.TryEnqueue(new SessionMessage.ContentLoaded());
        actor.TryEnqueue(new SessionMessage.ZoneReadyReceived(new ZoneReady(TestActorFactory.ZoneA, Guid.CreateVersion7())));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.NotReady, actor.CloseReason);
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task Peer_protocol_error_is_terminal_and_never_answered()
    {
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport);
        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        actor.TryEnqueue(new SessionMessage.PeerProtocolError(new WireProtocolError(8, "peer detail")));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.PeerProtocolError, actor.CloseReason);
        Assert.Empty(transport.Sent);
        Assert.Single(transport.Closes);
    }

    [Fact]
    public async Task Drain_runs_the_steps_in_order_and_closes_the_transport_last()
    {
        var order = new List<string>();
        var drain = new RecordingDrainSteps { Order = order };
        var transport = new RecordingTransport(order);
        var actor = TestActorFactory.Create(transport: transport, drain: drain);
        await ActivateAsync(actor);
        order.Clear();

        actor.TryEnqueue(new SessionMessage.Disconnect(SessionCloseReason.ClientRequest));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionCloseReason.ClientRequest, transport.Closes.Single());
        Assert.Equal(["stop", "flush", "release", "party", "trade", "transport"], order);
    }

    [Fact]
    public async Task Disconnecting_during_load_still_flushes_before_closing()
    {
        var drain = new RecordingDrainSteps();
        var actor = TestActorFactory.Create(drain: drain);
        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
        actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(Guid.CreateVersion7()));
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        actor.TryEnqueue(new SessionMessage.CharacterSelected(Guid.CreateVersion7()));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        actor.TryEnqueue(new SessionMessage.Disconnect(SessionCloseReason.ClientRequest));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["stop", "flush", "release", "party", "trade"], drain.Steps);
    }

    private static async Task ActivateAsync(SessionActor actor)
    {
        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
        actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(Guid.CreateVersion7()));
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        actor.TryEnqueue(new SessionMessage.CharacterSelected(Guid.CreateVersion7()));
        actor.TryEnqueue(new SessionMessage.ContentLoaded());
        actor.TryEnqueue(new SessionMessage.ZoneReadyReceived(new ZoneReady(TestActorFactory.ZoneA, Guid.CreateVersion7())));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
    }
}
