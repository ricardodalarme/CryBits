using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using System.Buffers;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Pins the keyframe pacing contract: a paced request is answered with the cached payload, never with a
/// protocol error, and only a committed fresh encode starts the pacing window.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class KeyframePacingTests
{
    [Fact]
    public async Task AReplayedRequestSendsOneKeyframeAndNoProtocolError()
    {
        var harness = new ReplicationHarness();
        _ = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(0);

        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new SessionFrames(transport), new RecordingTransport());

        KeyframeResponseResult first = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(first.Success);
        await sender.SendKeyframeResponseAsync(first, TestContext.Current.CancellationToken);

        harness.Advance();
        KeyframeResponseResult replay = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(replay.Success);
        Assert.True(replay.Replayed);
        Assert.True(replay.AlreadySentThisTick);
        await sender.SendKeyframeResponseAsync(replay, TestContext.Current.CancellationToken);

        // The first keyframe is still outstanding and within the one-second pacing window, so nothing more is sent.
        Assert.Single(transport.Sent);
        Assert.Equal(first.Payload.ToArray(), replay.Payload.ToArray());

        foreach ((ChannelKind channel, DeliveryMode delivery, byte[] payload) in transport.Sent)
        {
            FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(payload));
            Assert.True(frame.Success);
            Assert.Equal(ChannelKind.Bulk, channel);
            Assert.Equal(DeliveryMode.ReliableOrdered, delivery);
            Assert.Equal(MessageIds.KeyframeResponse, frame.Header.MessageId);
        }
    }

    [Fact]
    public async Task RepeatedRequestsInOneTickProduceOneKeyframeSend()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(0);

        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new SessionFrames(transport), new RecordingTransport());

        var results = new List<KeyframeResponseResult>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            KeyframeResponseResult result = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
            Assert.True(result.Success);
            results.Add(result);
            await sender.SendKeyframeResponseAsync(result, TestContext.Current.CancellationToken);
        }

        // One encode, one frame: the retries return the same payload and the sender drops the duplicates
        // because the reliable ordered channel already holds the identical keyframe.
        Assert.All(results, result => Assert.Equal(results[0].SnapshotSequence, result.SnapshotSequence));
        Assert.All(results, result => Assert.Equal(results[0].Payload.ToArray(), result.Payload.ToArray()));
        Assert.Equal(2, results.Count(result => result.Replayed));
        Assert.Equal(2, results.Count(result => result.AlreadySentThisTick));

        var frame = Assert.Single(transport.Sent);
        Assert.Equal(ChannelKind.Bulk, frame.Channel);
        Assert.Equal(MessageIds.KeyframeResponse, Decode(frame.Payload).Header.MessageId);

        Assert.True(harness.Builder.TryGetLedger(harness.Session, out var ledger));
        Assert.Equal(1, ledger.Backlog);
        Assert.Equal(2u, ledger.NextSequence);
    }

    [Fact]
    public void ARequestAfterAZoneChangeServesAFreshKeyframeInsideTheInterval()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        Assert.True(harness.Builder.BuildKeyframeResponse(harness.Observer, EncodeKeyframeRequest(0)).Success);

        var nextZone = ReplicationTestKit.NewZone(zoneId: new ZoneId(Guid.Parse("c0c0c0c0-0000-0000-0000-000000000001")));
        _ = harness.Interest.RegisterZone(nextZone);
        var builder = new SnapshotBuilder(nextZone, ReplicationTestKit.Projection());

        // The zone change resets the observer: aliases are released, the baseline is cleared, and the
        // keyframe requirement is set. The old cached payload binds aliases of the previous zone.
        harness.Interest.SetZone(harness.Session, nextZone.Id, ReplicationTestKit.Place(5, 5));
        var visible = new List<EntityHandle>();
        _ = harness.Interest.Query(harness.Session, visible);

        KeyframeResponseResult response = builder.BuildKeyframeResponse(
            harness.Observer,
            EncodeKeyframeRequest(0, nextZone.Id));

        Assert.True(response.Success);
        Assert.False(response.Replayed);

        KeyframeResponseReadResult decoded = KeyframeCodec.ReadResponse(
            new ReadOnlySequence<byte>(response.Payload));
        Assert.True(decoded.Success);
        Assert.Equal(nextZone.Id, decoded.Response.Zone);

        SnapshotReadResult snapshot = SnapshotCodec.Read(
            new ReadOnlySequence<byte>(decoded.Response.Payload));
        Assert.True(snapshot.Success);
        Assert.Equal(nextZone.Id, snapshot.Header.Zone);
        Assert.True((snapshot.Header.Flags & SnapshotFlags.Keyframe) != 0);
    }

    [Fact]
    public void AFailedKeyframeEncodeDoesNotStartThePacingWindow()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(0);

        KeyframeResponseResult first = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(first.Success);
        harness.Ack(first.SnapshotSequence);

        // Advance past the interval and make the keyframe unencodable: the attempt must fail without
        // replacing the cache or starting a new pacing window.
        for (var tick = 0; tick < harness.Builder.FlowPolicy.KeyframeMinIntervalTicks - 1; tick++)
        {
            harness.Advance();
        }

        ZoneBeginTick(harness);
        EntityHandle broken = AddBrokenNpc(harness);
        harness.Sync();
        harness.Advance();

        KeyframeResponseResult failed = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.False(failed.Success);
        Assert.Equal(KeyframeResponseErrorCode.Invariant, failed.ErrorCode);

        // Fix the world and add an entity: a later request must build fresh (the failure must not have
        // restarted the window), so the new entity is present.
        ZoneBeginTick(harness);
        ReplicationTestKit.Despawn(harness.Zone, broken);
        EntityHandle added = ReplicationTestKit.NewNpc(harness.Zone, 14, 10);
        harness.Zone.EndTick();
        harness.Sync();

        KeyframeResponseResult fresh = harness.Builder.BuildKeyframeResponse(harness.Observer, request);

        Assert.True(fresh.Success);
        Assert.False(fresh.Replayed);
        Assert.True(fresh.SnapshotSequence > first.SnapshotSequence);

        KeyframeResponseReadResult decoded = KeyframeCodec.ReadResponse(
            new ReadOnlySequence<byte>(fresh.Payload));
        SnapshotReadResult snapshot = SnapshotCodec.Read(
            new ReadOnlySequence<byte>(decoded.Response.Payload));
        Assert.Contains(
            harness.Zone.World.Entities.Key(added),
            snapshot.Spawns.Select(spawn => spawn.Key));
    }

    [Fact]
    public void ReleasingTheSessionDropsTheCachedKeyframe()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(0);

        Assert.True(harness.Builder.BuildKeyframeResponse(harness.Observer, request).Success);
        Assert.True(harness.Builder.Release(harness.Session));

        KeyframeResponseResult rebuilt = harness.Builder.BuildKeyframeResponse(harness.Observer, request);

        // The cache is per observer and bounded; a released session must not keep a payload alive.
        Assert.True(rebuilt.Success);
        Assert.False(rebuilt.Replayed);
    }

    [Fact]
    public async Task ThirtyRapidKeyframeRequestsEmitOnlyOneReliableKeyframe()
    {
        var harness = new ReplicationHarness();
        _ = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(0);

        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new SessionFrames(transport), new RecordingTransport());

        for (var tick = 0; tick < 30; tick++)
        {
            KeyframeResponseResult response = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
            Assert.True(response.Success);
            await sender.SendKeyframeResponseAsync(response, TestContext.Current.CancellationToken);

            // Even if the client acknowledges the first keyframe immediately, the one-second pacing window
            // prevents another reliable keyframe from being emitted inside 30 ticks.
            if (tick == 0)
            {
                harness.Ack(response.SnapshotSequence);
            }

            harness.Advance();
        }

        Assert.Single(transport.Sent);
        Assert.Equal(ChannelKind.Bulk, transport.Sent[0].Channel);
        Assert.Equal(DeliveryMode.ReliableOrdered, transport.Sent[0].Delivery);
        Assert.Equal(MessageIds.KeyframeResponse, Decode(transport.Sent[0].Payload).Header.MessageId);
    }

    [Fact]
    public async Task RequestsWhileAReliableKeyframeIsOutstandingSendNothing()
    {
        var harness = new ReplicationHarness();
        _ = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(0);

        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new SessionFrames(transport), new RecordingTransport());

        // First request emits one reliable keyframe; client never acknowledges it.
        KeyframeResponseResult first = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(first.Success);
        await sender.SendKeyframeResponseAsync(first, TestContext.Current.CancellationToken);

        // Even past the 30-tick pacing interval, while the reliable keyframe is still outstanding
        // (up to KeyframeResendTicks), subsequent requests emit nothing.
        for (var tick = 0; tick < harness.Builder.FlowPolicy.KeyframeMinIntervalTicks + 5; tick++)
        {
            harness.Advance();
            KeyframeResponseResult retry = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
            Assert.True(retry.Success);
            Assert.True(retry.AlreadySentThisTick);
            await sender.SendKeyframeResponseAsync(retry, TestContext.Current.CancellationToken);
        }

        Assert.Single(transport.Sent);
    }

    [Fact]
    public void AMalformedRequestStillBecomesAProtocolError()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        KeyframeResponseResult malformed = harness.Builder.BuildKeyframeResponse(harness.Observer, [0x01, 0x02]);

        Assert.False(malformed.Success);
        Assert.Equal(KeyframeResponseErrorCode.MalformedRequest, malformed.ErrorCode);
    }

    private static void ZoneBeginTick(ReplicationHarness harness) =>
        harness.Zone.BeginTick(new CryBits.Core.Time.Tick(harness.Zone.Tick.Value + 1), harness.Content);

    private static EntityHandle AddBrokenNpc(ReplicationHarness harness)
    {
        EntityHandle broken = harness.Zone.World.Create(EntityKey.New());
        _ = harness.Zone.World.Add(broken, ReplicationTestKit.Place(11, 10));
        _ = harness.Zone.World.Add(broken, new NpcState(ReplicationTestKit.NpcId, EntityHandle.None, 0, 0));
        ReplicationTestKit.Index(harness.Zone, broken);

        harness.Zone.EndTick();
        return broken;
    }

    private static byte[] EncodeKeyframeRequest(uint lastSequence, ZoneId? zone = null)
    {
        var buffer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.KeyframeRequest,
            new CryBits.Networking.Messages.KeyframeRequest(
                (zone ?? ReplicationTestKit.ZoneId).Value,
                lastSequence),
            buffer));
        return buffer.WrittenSpan.ToArray();
    }

    private static FrameReadResult Decode(byte[] framed) =>
        FrameCodec.Read(new ReadOnlySequence<byte>(framed));
}
