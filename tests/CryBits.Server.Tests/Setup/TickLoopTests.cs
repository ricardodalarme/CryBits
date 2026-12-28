using System.Buffers;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Integration;
using CryBits.Server.Tests.Replication;
using CryBits.Testing;

namespace CryBits.Server.Tests.Setup;

/// <summary>
/// End-to-end coverage of the composed tick: framed command, decoder, world, snapshot, keyframe, and
/// observer release.
/// </summary>
public sealed class TickLoopTests
{
    [Fact]
    public async Task A_framed_command_changes_the_world_and_is_replicated()
    {
        using var harness = new RuntimeHarness();
        var player = harness.SpawnPlayer();
        var session = await harness.JoinAsync();

        harness.Tick();

        Assert.True(harness.Interest.TryGetObserver(session.Id, out var observer));
        var alias = observer.LocalPlayer;
        Assert.False(alias.IsNone);

        Assert.True(
            harness.QueueCommand(
                session,
                RuntimeHarness.FrameCommand(MessageIds.Move, new Move(alias.Value, 1, 1, MovementMode.Walk)),
                sequence: 1
            )
        );

        var result = harness.Tick();

        Assert.Equal(1, result.CommandsAccepted);
        Assert.Equal(0, result.CommandsRejected);
        Assert.Equal(11, harness.Zone.World.Read<Position>(player).Tile.X);
        Assert.Equal(1, harness.Metrics.CommandsAcceptedCount);

        var payload = session.Snapshots[^1];
        var decoded = SnapshotCodec.Read(new ReadOnlySequence<byte>(payload));

        // The client never acknowledged the first snapshot, so this one is a keyframe that carries the
        // player at its new position. A delta needs an acknowledged baseline (the next test covers that).
        Assert.Equal(SnapshotFlags.Keyframe, decoded.Header.Flags & SnapshotFlags.Keyframe);
        Assert.Contains(decoded.Spawns, spawn => spawn.Id == alias);
    }

    [Fact]
    public async Task An_acknowledged_snapshot_becomes_the_delta_baseline()
    {
        using var harness = new RuntimeHarness();
        _ = harness.SpawnPlayer();
        var session = await harness.JoinAsync();

        // The first snapshot of a fresh observer is a keyframe; acknowledge it so it becomes the baseline.
        harness.Tick();
        var keyframe = SnapshotCodec.Read(new ReadOnlySequence<byte>(Assert.Single(session.Snapshots)));

        Assert.NotEqual(SnapshotFlags.None, keyframe.Header.Flags & SnapshotFlags.Keyframe);
        Assert.True(session.Actor.Observer.AcknowledgeSnapshot(keyframe.Header.SnapshotSequence));

        var alias = keyframe.Spawns[0].Id;
        Assert.True(
            harness.QueueCommand(
                session,
                RuntimeHarness.FrameCommand(
                    MessageIds.Move,
                    new Move(alias.Value, 2, 17, MovementMode.Walk),
                    sequence: 2
                ),
                sequence: 2
            )
        );

        var moved = harness.Tick();

        var deltaPayload = session.Snapshots[^1];
        var delta = SnapshotCodec.Read(new ReadOnlySequence<byte>(deltaPayload));

        Assert.Equal(keyframe.Header.SnapshotSequence, delta.Header.BaselineSequence);
        Assert.Equal(SnapshotFlags.None, delta.Header.Flags);
        Assert.True(
            delta.Updates.Any(update => update.Id == alias),
            $"accepted={moved.CommandsAccepted} rejected={moved.CommandsRejected} updates={delta.Updates.Count} spawns={delta.Spawns.Count}"
        );
    }

    [Fact]
    public async Task A_keyframe_request_returns_a_decodable_keyframe()
    {
        using var harness = new RuntimeHarness();
        _ = harness.SpawnPlayer();
        var session = await harness.JoinAsync();
        harness.Tick();

        Assert.True(
            harness.QueueCommand(
                session,
                RuntimeHarness.FrameControl(MessageIds.KeyframeRequest, new KeyframeRequest(harness.ZoneId.Value, 0)),
                sequence: 1,
                channel: ChannelKind.Control
            )
        );

        var result = harness.Tick();

        Assert.Equal(1, result.KeyframeRequests);
        Assert.Equal(1, harness.Metrics.KeyframeServedCount);
        Assert.Empty(session.ControlFrames);

        var frame = Assert.Single(session.BulkFrames);
        var read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));
        Assert.True(read.Success);
        Assert.Equal(MessageIds.KeyframeResponse, read.Header.MessageId);

        var body = read.Payload.IsSingleSegment ? read.Payload.First.ToArray() : read.Payload.ToArray();

        Assert.True(
            MessageRegistry.TryRead(MessageIds.KeyframeResponse, body, out var message, out var decodeError),
            decodeError.Detail
        );

        var response = Assert.IsType<KeyframeResponse>(message);
        Assert.Equal(harness.ZoneId.Value, response.ZoneId);

        var keyframe = SnapshotCodec.Read(new ReadOnlySequence<byte>(response.Payload));
        Assert.Equal(SnapshotFlags.Keyframe, keyframe.Header.Flags & SnapshotFlags.Keyframe);
        Assert.Equal(response.SnapshotSequence, keyframe.Header.SnapshotSequence);
        Assert.Equal(harness.ZoneId, keyframe.Header.Zone);
    }

    [Fact]
    public async Task A_stale_zone_keyframe_request_is_dropped_not_a_protocol_error()
    {
        using var harness = new RuntimeHarness();
        _ = harness.SpawnPlayer();
        var session = await harness.JoinAsync();
        harness.Tick();

        // A control frame can outlive a zone change by one tick: the request names a zone the observer left.
        Assert.True(
            harness.QueueCommand(
                session,
                RuntimeHarness.FrameControl(MessageIds.KeyframeRequest, new KeyframeRequest(Guid.CreateVersion7(), 0)),
                sequence: 1,
                channel: ChannelKind.Control
            )
        );

        var result = harness.Tick();

        Assert.Equal(1, result.KeyframeRequests);
        Assert.Equal(1, harness.Metrics.KeyframeDroppedCount);
        Assert.Equal(0, harness.Metrics.KeyframeFailedCount);
        Assert.Empty(session.ControlFrames);
        Assert.Equal(SessionState.Active, session.Actor.State);
    }

    [Fact]
    public async Task A_disconnect_releases_the_observer_every_builder_and_the_binding()
    {
        using var harness = new RuntimeHarness(withSecondZone: true);
        var player = harness.SpawnPlayer();
        var session = await harness.JoinAsync();

        harness.Tick();
        Assert.Equal(1, harness.Interest.ObserverCount);
        Assert.Equal(1, harness.Host.ObserverCount);

        // The character warps: a fresh entity in the second zone with the same durable key, and an actor
        // that already observes it. The next tick moves the ledger and releases the old zone's.
        _ = ReplicationTestKit.NewPlayer(harness.SecondZone!, 10, 10, "Hero", harness.Zone.World.Entities.Key(player));
        session.Actor.Observer.EnterZone(harness.SecondZoneId);

        harness.Tick();

        Assert.True(harness.Host.Replicator.TryGetBuilder(harness.ZoneId, out var first));
        Assert.True(harness.Host.Replicator.TryGetBuilder(harness.SecondZoneId, out var second));
        Assert.False(first.TryGetLedger(session.Id, out _));
        Assert.True(second.TryGetLedger(session.Id, out _));

        var snapshotsBefore = session.Snapshots.Count;

        // The session closes and leaves the manager: the next tick must retire every tick-side fact.
        await session.Actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        harness.Sessions.Live.Remove(session.Actor);

        harness.Tick();

        Assert.Equal(0, harness.Interest.ObserverCount);
        Assert.Equal(0, harness.Host.ObserverCount);
        Assert.Equal(0, harness.Persistence.Roster.BoundCharacterCount);
        Assert.False(first.TryGetLedger(session.Id, out _));
        Assert.False(second.TryGetLedger(session.Id, out _));
        Assert.False(harness.Host.Observers.TryGetEmitter(session.Id, out _));
        Assert.Equal(snapshotsBefore, session.Snapshots.Count);
    }

    [Fact]
    public async Task A_protocol_rejection_is_delivered_as_a_framed_error()
    {
        using var harness = new RuntimeHarness();
        _ = harness.SpawnPlayer();
        var session = await harness.JoinAsync();
        harness.Tick();

        // A control message carried on the command stream names no acting entity, so it cannot travel as a
        // CommandRejected event: the client is answered with a framed ProtocolError instead of silence.
        Assert.True(
            harness.QueueCommand(
                session,
                RuntimeHarness.FrameControl(MessageIds.KeyframeRequest, new KeyframeRequest(harness.ZoneId.Value, 0)),
                sequence: 1
            )
        );

        var result = harness.Tick();

        Assert.Equal(1, result.CommandsRejected);
        Assert.Equal(1, harness.Metrics.ProtocolErrorCount);
        Assert.Empty(session.BulkFrames);

        var frame = Assert.Single(session.ControlFrames);
        var read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));

        Assert.True(read.Success);
        Assert.Equal(MessageIds.ProtocolError, read.Header.MessageId);

        var body = read.Payload.IsSingleSegment ? read.Payload.First.ToArray() : read.Payload.ToArray();

        Assert.True(
            MessageRegistry.TryRead(MessageIds.ProtocolError, body, out var message, out var decodeError),
            decodeError.Detail
        );

        var error = Assert.IsType<ProtocolError>(message);
        Assert.Equal((ushort)ProtocolErrorCode.BadFrame, error.Code);
        Assert.Equal(SessionState.Active, session.Actor.State);
    }

    [Fact]
    public async Task A_queued_keyframe_request_is_dropped_when_the_session_disconnects()
    {
        using var harness = new RuntimeHarness();
        _ = harness.SpawnPlayer();
        var session = await harness.JoinAsync();
        harness.Tick();

        Assert.True(
            harness.QueueCommand(
                session,
                RuntimeHarness.FrameControl(MessageIds.KeyframeRequest, new KeyframeRequest(harness.ZoneId.Value, 0)),
                sequence: 1,
                channel: ChannelKind.Control
            )
        );

        // The request is pending when the session disconnects; a released observer must never answer it.
        await session.Actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        harness.Sessions.Live.Remove(session.Actor);

        _ = harness.Tick();

        Assert.Equal(0, harness.Metrics.KeyframeServedCount);
        Assert.Empty(session.BulkFrames);
        Assert.Empty(session.ControlFrames);
        Assert.Equal(0, harness.Host.ObserverCount);
    }

    [Fact]
    public async Task Two_zones_replicate_disjoint_entity_sets()
    {
        using var harness = new RuntimeHarness(withSecondZone: true);

        var firstPlayer = harness.SpawnPlayer();
        var firstKey = harness.Zone.World.Entities.Key(firstPlayer);
        var first = await harness.JoinAsync(key: firstKey);

        var secondKey = EntityKey.New();
        var secondPlayer = ReplicationTestKit.NewPlayer(harness.SecondZone!, 12, 12, "Rival", secondKey);
        var second = await harness.JoinAsync(
            record: TestData.Character(name: "Rival", characterId: Guid.CreateVersion7()),
            key: secondKey
        );

        // A zone handoff by one session: the other keeps observing the first zone.
        second.Actor.Observer.EnterZone(harness.SecondZoneId);

        harness.Tick();

        Assert.Equal(2, harness.Host.ObserverCount);

        var firstSnapshot = DecodeSnapshots(first);
        var secondSnapshot = DecodeSnapshots(second);

        Assert.Equal(harness.ZoneId, firstSnapshot.Header.Zone);
        Assert.Equal(harness.SecondZoneId, secondSnapshot.Header.Zone);
        Assert.Contains(firstSnapshot.Spawns, spawn => spawn.Key == firstKey);
        Assert.DoesNotContain(firstSnapshot.Spawns, spawn => spawn.Key == secondKey);
        Assert.Contains(secondSnapshot.Spawns, spawn => spawn.Key == secondKey);
        Assert.DoesNotContain(secondSnapshot.Spawns, spawn => spawn.Key == firstKey);
    }

    private static SnapshotReadResult DecodeSnapshots(JoinedSession session) =>
        SnapshotCodec.Read(new ReadOnlySequence<byte>(session.Snapshots[^1]));

    [Fact]
    public async Task Gameplay_events_share_the_session_frame_sequence()
    {
        using var harness = new RuntimeHarness();
        var player = harness.SpawnPlayer();
        var session = await harness.JoinAsync();
        harness.Tick();

        Assert.True(harness.Host.Observers.TryGetEmitter(session.Id, out var emitter));

        var line = ModuleFrames.Event(
            new Gameplay.Shared.Chat.ChatLine(
                player,
                Gameplay.Shared.Chat.ChatChannel.Local,
                "hello",
                harness.CurrentTick,
                string.Empty,
                default,
                string.Empty,
                string.Empty
            )
        );

        Assert.True(await emitter.EmitModuleAsync(line, TestContext.Current.CancellationToken));
        Assert.True(await emitter.EmitModuleAsync(line, TestContext.Current.CancellationToken));

        // One counter per channel lives in SessionFrames; the emitter never owns a sequence of its own.
        uint[] sequences =
        [
            .. session.ControlFrames.Select(frame =>
                FrameCodec.Read(new ReadOnlySequence<byte>(frame)).Header.Sequence
            ),
        ];

        Assert.Equal([0u, 1u], sequences);
    }

    [Fact]
    public async Task A_zone_fault_restarts_the_zone_and_the_next_tick_still_runs()
    {
        var system = new ThrowingProbeSystem();
        using var harness = new RuntimeHarness(systems: [system]);
        _ = harness.SpawnPlayer();
        _ = await harness.JoinAsync();
        var broken = harness.LiveZone;

        var faulted = harness.Tick();

        Assert.True(faulted.IsFaulted);
        Assert.Equal(1, faulted.ZonesFaulted);
        Assert.NotSame(broken, harness.LiveZone);

        // ADR-069: the faulted zone is discarded and rebuilt from content; the next tick runs on the new one.
        var restarted = harness.Tick();

        Assert.False(restarted.IsFaulted);
        Assert.Equal(1, restarted.ZonesTicked);
        Assert.Equal(2, system.Calls);
    }
}
