using System.Buffers;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Characters;
using CryBits.Server.Sessions;
using WireProtocolError = CryBits.Networking.Messages.ProtocolError;

namespace CryBits.Server.Tests.Sessions;

/// <summary>Verifies the session actor lifecycle, backpressure, and close-once rules.</summary>
public sealed class SessionActorTests
{
    [Fact]
    public async Task A_closed_session_already_has_its_close_reason()
    {
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport);
        var seen = (State: SessionState.Connecting, Reason: SessionCloseReason.None);
        transport.Closing = () => seen = (actor.State, actor.CloseReason);

        await actor.DrainAsync(SessionCloseReason.Timeout, TestContext.Current.CancellationToken);

        Assert.Equal((SessionState.Closed, SessionCloseReason.Timeout), seen);
    }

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
    public async Task A_snapshot_acknowledgement_for_the_zone_left_is_ignored_after_a_handoff()
    {
        var actor = TestActorFactory.Create();
        await ActivateAsync(actor);

        var first = new ZoneId(TestActorFactory.ZoneA);
        var second = new ZoneId(Guid.CreateVersion7());

        actor.TryEnqueue(new SessionMessage.SnapshotAcknowledged(9, 4, first));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        Assert.Equal(9u, actor.Observer.LastAckedSnapshot);

        // The tick thread hands the session to its new zone while an old-zone acknowledgement is in flight.
        actor.Observer.EnterZone(second);
        actor.TryEnqueue(new SessionMessage.SnapshotAcknowledged(9, 4, first));
        actor.TryEnqueue(new SessionMessage.SnapshotAcknowledged(3, 2, second));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(second, actor.Observer.Zone);
        Assert.Equal(3u, actor.Observer.LastAckedSnapshot);
        Assert.Equal(2u, actor.Observer.LastAckedInput);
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
        Assert.Equal(["stop", "enqueue", "release", "party", "trade"], drain.Steps);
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
        Assert.Equal(["stop", "enqueue", "release", "party", "trade", "transport"], order);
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

        Assert.Equal(["stop", "enqueue", "release", "party", "trade"], drain.Steps);
    }

    [Fact]
    public async Task Command_reaches_the_ingress_sink_with_its_session_and_sequence()
    {
        var commands = new RecordingCommandSink();
        var actor = TestActorFactory.Create(commands: commands);
        await ActivateAsync(actor);

        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Commands, new byte[] { 7, 8 }));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        var command = Assert.Single(commands.Commands);
        Assert.Equal(actor.Id, command.SessionId);
        Assert.Equal(ChannelKind.Commands, command.Channel);
        Assert.Equal(0u, command.Sequence);
        Assert.Equal(new byte[] { 7, 8 }, command.Payload.ToArray());
    }

    [Fact]
    public async Task Admin_frames_use_the_ingress_sequence_and_budget()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeServerClock();
        var transport = new RecordingTransport();
        var admin = new FakeAdminService();
        var actor = TestActorFactory.Create(
            clock,
            transport,
            admin: admin,
            ingressOptions: new CryBits.Server.Ingress.ServerIngressOptions
            {
                CommandsPerSecond = 1,
                BurstCapacity = 1,
            });
        await ActivateAsync(actor);

        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Control, AdminFrame(5)));
        await actor.ProcessAllAsync(ct);
        Assert.Equal(1, admin.Calls);
        var first = Assert.Single(transport.Sent);
        Assert.Equal(MessageIds.AdminCommandResult, Decode(first.Payload).Header.MessageId);

        // The single-token burst is spent: a second frame at the same time is dropped silently.
        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Control, AdminFrame(6)));
        await actor.ProcessAllAsync(ct);
        Assert.Equal(1, admin.Calls);
        Assert.Single(transport.Sent);

        // After the clock refills the budget a replayed sequence is refused before execute.
        clock.Advance(1_000);
        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Control, AdminFrame(5)));
        await actor.ProcessAllAsync(ct);
        Assert.Equal(1, admin.Calls);
        Assert.Equal(2, transport.Sent.Count);
        var sequenceError = Decode(transport.Sent[1].Payload);
        Assert.Equal(MessageIds.ProtocolError, sequenceError.Header.MessageId);
        var payload = sequenceError.Payload.ToArray();
        Assert.Equal(
            (ushort)ProtocolErrorCode.InvalidState,
            Assert.IsType<WireProtocolError>(Read(MessageIds.ProtocolError, payload)).Code);

        // The invalid frame spent its token too, like ingress; refill then accept the next sequence.
        clock.Advance(1_000);
        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Control, AdminFrame(6)));
        await actor.ProcessAllAsync(ct);
        Assert.Equal(2, admin.Calls);
        Assert.Equal(3, transport.Sent.Count);
    }

    [Fact]
    public async Task Admin_frame_refreshes_the_active_idle_deadline()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeServerClock();
        var admin = new FakeAdminService();
        var actor = TestActorFactory.Create(
            clock,
            activeIdleTimeout: 1_000,
            admin: admin);
        await ActivateAsync(actor);

        clock.Advance(900);
        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Control, AdminFrame(1)));
        await actor.ProcessAllAsync(ct);
        Assert.Equal(1, admin.Calls);
        Assert.Equal(SessionState.Active, actor.State);

        clock.Advance(900);
        await actor.PollTimeoutAsync(ct);
        Assert.Equal(SessionState.Active, actor.State);

        clock.Advance(200);
        await actor.PollTimeoutAsync(ct);
        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.Timeout, actor.CloseReason);
    }

    [Fact]
    public async Task Admin_frame_sequence_rejects_a_replay_without_closing_the_session()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new RecordingTransport();
        var admin = new FakeAdminService();
        var actor = TestActorFactory.Create(transport: transport, admin: admin);
        await ActivateAsync(actor);

        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Control, AdminFrame(1)));
        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Control, AdminFrame(1)));
        await actor.ProcessAllAsync(ct);

        Assert.Equal(1, admin.Calls);
        Assert.Equal(SessionState.Active, actor.State);
        Assert.Equal(2, transport.Sent.Count);
        Assert.Equal(MessageIds.AdminCommandResult, Decode(transport.Sent[0].Payload).Header.MessageId);
        Assert.Equal(MessageIds.ProtocolError, Decode(transport.Sent[1].Payload).Header.MessageId);
    }

    [Fact]
    public async Task Queued_command_is_discarded_when_a_drain_starts()
    {
        var commands = new RecordingCommandSink();
        var drain = new RecordingDrainSteps();
        var actor = TestActorFactory.Create(drain: drain, commands: commands);
        await ActivateAsync(actor);

        actor.TryEnqueue(new SessionMessage.Disconnect(SessionCloseReason.ClientRequest));
        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Commands, new byte[] { 1 }));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Empty(commands.Commands);
        Assert.Equal(["stop", "enqueue", "release", "party", "trade"], drain.Steps);
    }

    [Fact]
    public async Task Active_commands_refresh_the_idle_deadline()
    {
        var clock = new FakeServerClock();
        var actor = TestActorFactory.Create(clock, activeIdleTimeout: 1_000);
        await ActivateAsync(actor);

        clock.Advance(900);
        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Commands, new byte[] { 1 }));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Active, actor.State);

        clock.Advance(900);
        await actor.PollTimeoutAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Active, actor.State);

        clock.Advance(200);
        await actor.PollTimeoutAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.Timeout, actor.CloseReason);
    }

    [Fact]
    public async Task Framed_protocol_error_decodes_with_the_frame_codec()
    {
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        var frame = Assert.Single(transport.Sent);
        var decoded = FrameCodec.Read(new ReadOnlySequence<byte>(frame.Payload));
        Assert.True(decoded.Success);
        Assert.Equal(MessageIds.ProtocolError, decoded.Header.MessageId);
        Assert.Equal(MessageChannel.Control, decoded.Header.Channel);
        Assert.Equal(0u, decoded.Header.Sequence);

        var payload = decoded.Payload.ToArray();
        var error = (WireProtocolError)Read(MessageIds.ProtocolError, payload);
        Assert.Equal((ushort)8, error.Code);
        Assert.Equal(ChannelKind.Control, frame.Channel);
        Assert.Equal(DeliveryMode.ReliableOrdered, frame.Delivery);
    }

    [Fact]
    public async Task Authentication_failure_sends_a_framed_auth_result_refusal()
    {
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
        actor.TryEnqueue(new SessionMessage.AuthenticationFailed("auth.invalid_credentials"));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        var frame = Assert.Single(transport.Sent);
        var decoded = FrameCodec.Read(new ReadOnlySequence<byte>(frame.Payload));
        Assert.True(decoded.Success);
        Assert.Equal(MessageIds.AuthResult, decoded.Header.MessageId);
        Assert.Equal(MessageChannel.Control, decoded.Header.Channel);

        var refusal = (AuthResult)Read(MessageIds.AuthResult, decoded.Payload.ToArray());
        Assert.Equal((ushort)5, refusal.ErrorCode);
        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Single(transport.Closes);
    }

    [Fact]
    public async Task Duplicate_client_hello_is_a_protocol_violation_and_closes_once()
    {
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport);
        var disconnects = 0;
        actor.Disconnected += (_, _) => disconnects++;

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.ClientHelloReceived(default!));
        actor.TryEnqueue(new SessionMessage.ClientHelloReceived(default!));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.ProtocolViolation, actor.CloseReason);
        Assert.Single(transport.Sent);
        Assert.Single(transport.Closes);
        Assert.Equal(1, disconnects);
    }

    [Fact]
    public void Receive_callback_only_enqueues_and_never_drains()
    {
        var drain = new RecordingDrainSteps();
        var actor = TestActorFactory.Create(drain: drain);
        var router = new SessionReceiveRouter(
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        router.OnReceived(actor, TransportReceiveResult.Ok(ChannelKind.Commands, new byte[] { 1, 2 }));
        Assert.Equal(1, actor.InboxCount);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        Assert.Equal(2, actor.InboxCount);
        Assert.Empty(drain.Steps);
    }

    [Fact]
    public void Full_inbox_requests_a_non_blocking_abort_instead_of_draining_inline()
    {
        var drain = new RecordingDrainSteps();
        var actor = TestActorFactory.Create(drain: drain, capacity: 1);

        Assert.True(actor.TryEnqueue(new SessionMessage.TransportAccepted()));
        var router = new SessionReceiveRouter(
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        router.OnReceived(actor, TransportReceiveResult.Ok(ChannelKind.Commands, new byte[] { 1 }));

        Assert.Equal(SessionCloseReason.InternalError, actor.AbortReason);
        Assert.Empty(drain.Steps);
        Assert.Equal(1, actor.InboxCount);
    }

    [Fact]
    public async Task Projecting_simulation_state_updates_the_snapshot_the_drain_enqueues()
    {
        var drain = new RecordingDrainSteps();
        var actor = TestActorFactory.Create(drain: drain);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
        actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(Guid.CreateVersion7()));
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        actor.TryEnqueue(new SessionMessage.CharacterSelected(Guid.CreateVersion7()));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        var spawn = CharacterStateMapper.ToSpawn(TestData.Character(), EntityKey.New(), 0).Value;
        Assert.True(await actor.AttachCharacterAsync(spawn, TestContext.Current.CancellationToken));

        var projected = spawn.State with { Level = 9, Tile = new CryBits.Core.Math.TilePosition(9, 10) };
        Assert.True(await actor.ProjectCharacterStateAsync(projected, TestContext.Current.CancellationToken));

        actor.TryEnqueue(new SessionMessage.Disconnect(SessionCloseReason.ClientRequest));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(drain.Enqueued);
        Assert.Equal(9, drain.Enqueued!.State.Level);
        Assert.Equal(new CryBits.Core.Math.TilePosition(9, 10), drain.Enqueued.State.Tile);
    }

    [Fact]
    public async Task Active_command_sink_overflow_drains_the_session_before_close()
    {
        var drain = new RecordingDrainSteps();
        var transport = new RecordingTransport();
        var commands = new RecordingCommandSink { Accept = false };
        var actor = TestActorFactory.Create(transport: transport, drain: drain, commands: commands);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
        actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(Guid.CreateVersion7()));
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        actor.TryEnqueue(new SessionMessage.CharacterSelected(Guid.CreateVersion7()));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        var spawn = CharacterStateMapper.ToSpawn(TestData.Character(), EntityKey.New(), 0).Value;
        Assert.True(await actor.AttachCharacterAsync(spawn, TestContext.Current.CancellationToken));

        actor.TryEnqueue(new SessionMessage.ContentLoaded());
        actor.TryEnqueue(new SessionMessage.ZoneReadyReceived(new ZoneReady(TestActorFactory.ZoneA, Guid.CreateVersion7())));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Active, actor.State);

        actor.TryEnqueue(SessionMessage.CommandPayload.CopyOf(ChannelKind.Commands, new byte[] { 1 }));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.InternalError, actor.CloseReason);
        Assert.Equal(["stop", "enqueue", "release", "party", "trade"], drain.Steps);
        Assert.NotNull(drain.Enqueued);
        Assert.Single(transport.Closes);
        Assert.True(actor.HasDisconnected);
    }

    [Fact]
    public async Task Concurrent_drains_run_the_steps_and_close_exactly_once()
    {
        var drain = new RecordingDrainSteps();
        var transport = new RecordingTransport();
        var actor = TestActorFactory.Create(transport: transport, drain: drain);
        var disconnects = 0;
        actor.Disconnected += (_, _) => disconnects++;

        var first = actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken).AsTask();
        var second = actor.DrainAsync(SessionCloseReason.ServerShutdown, TestContext.Current.CancellationToken).AsTask();
        await Task.WhenAll(first, second).WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["stop", "enqueue", "release", "party", "trade"], drain.Steps);
        Assert.Single(transport.Closes);
        Assert.Equal(1, disconnects);
        Assert.Equal(SessionState.Closed, actor.State);
    }

    [Fact]
    public async Task Process_all_reports_no_progress_while_the_owner_is_parked()
    {
        var actor = TestActorFactory.Create();

        var blocked = actor.ProcessNextAsync(TestContext.Current.CancellationToken).AsTask();
        await Task.Delay(50, TestContext.Current.CancellationToken);

        var processed = await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, processed);

        await actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        await blocked.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Blocking_read_does_not_deadlock_process_all_and_drain()
    {
        var actor = TestActorFactory.Create();

        var blocked = actor.ProcessNextAsync(TestContext.Current.CancellationToken).AsTask();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        var processAll = actor.ProcessAllAsync(TestContext.Current.CancellationToken).AsTask();
        var drain = actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken).AsTask();

        await Task.WhenAll(blocked, processAll, drain).WaitAsync(
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Closed, actor.State);
    }

    [Fact]
    public async Task Cancelled_drain_reaches_the_terminal_state_and_rejects_late_work()
    {
        var drain = new BlockingDrainSteps();
        var actor = TestActorFactory.Create(drain: drain);
        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationStarted());
        actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(Guid.CreateVersion7()));
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        actor.TryEnqueue(new SessionMessage.CharacterSelected(Guid.CreateVersion7()));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        var attached = CharacterStateMapper.ToSpawn(TestData.Character(), EntityKey.New(), 0).Value;
        Assert.True(await actor.AttachCharacterAsync(attached, TestContext.Current.CancellationToken));

        using var cancellation = new CancellationTokenSource();

        var task = actor.DrainAsync(SessionCloseReason.ClientRequest, cancellation.Token).AsTask();
        await drain.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        await task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(drain.StepCancelled);
        Assert.Equal(SessionState.Closed, actor.State);
        Assert.Equal(SessionCloseReason.ClientRequest, actor.CloseReason);

        var spawn = CharacterStateMapper.ToSpawn(TestData.Character(), EntityKey.New(), 0).Value;
        Assert.False(await actor.AttachCharacterAsync(spawn, TestContext.Current.CancellationToken));
        Assert.False(await actor.ProjectCharacterStateAsync(
            attached.State,
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Already_cancelled_drain_still_reaches_the_terminal_state()
    {
        var actor = TestActorFactory.Create();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await actor.DrainAsync(SessionCloseReason.ClientRequest, cancellation.Token);

        Assert.Equal(SessionState.Closed, actor.State);
        var spawn = CharacterStateMapper.ToSpawn(TestData.Character(), EntityKey.New(), 0).Value;
        Assert.False(await actor.AttachCharacterAsync(spawn, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Attach_is_rejected_outside_the_loading_states_and_after_a_drain()
    {
        var actor = TestActorFactory.Create();
        var spawn = CharacterStateMapper.ToSpawn(TestData.Character(), EntityKey.New(), 0).Value;

        Assert.False(await actor.AttachCharacterAsync(spawn, TestContext.Current.CancellationToken));

        await actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);

        Assert.False(await actor.AttachCharacterAsync(spawn, TestContext.Current.CancellationToken));
        Assert.Equal(SessionState.Closed, actor.State);

        var drainingActor = TestActorFactory.Create();
        var drainingSpawn = CharacterStateMapper.ToSpawn(TestData.Character(), EntityKey.New(), 0).Value;
        var drain = drainingActor.DrainAsync(
            SessionCloseReason.ClientRequest,
            TestContext.Current.CancellationToken).AsTask();
        var lateAttach = drainingActor.AttachCharacterAsync(
            drainingSpawn,
            TestContext.Current.CancellationToken).AsTask();
        await drain.WaitAsync(TestContext.Current.CancellationToken);
        Assert.False(await lateAttach);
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

    private static object Read(ushort messageId, ReadOnlySpan<byte> payload)
    {
        Assert.True(MessageRegistry.TryRead(messageId, payload, out object? message));
        return message!;
    }

    private static FrameReadResult Decode(byte[] payload) =>
        FrameCodec.Read(new ReadOnlySequence<byte>(payload));

    private static byte[] AdminFrame(uint sequence, AdminActionKind action = AdminActionKind.Kick)
    {
        var body = new ArrayBufferWriter<byte>(64);
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.AdminCommandRequest,
            new AdminCommandRequest(action, "Alice", string.Empty, Guid.Empty, 0, 0),
            body));
        var framed = new ArrayBufferWriter<byte>(128);
        FrameCodec.Write(
            framed,
            FrameCodec.CreateHeader(
                MessageIds.AdminCommandRequest,
                FrameFlags.None,
                MessageChannel.Control,
                sequence,
                body.WrittenSpan),
            body.WrittenSpan);
        return framed.WrittenMemory.ToArray();
    }
}
