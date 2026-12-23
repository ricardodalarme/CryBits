using CryBits.Core.Ids;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;
using System.Buffers;
using WireKeyframeRequest = CryBits.Networking.Messages.KeyframeRequest;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers baseline recovery: journal gaps, missing baselines, aborted ticks, and keyframe requests.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class KeyframeRecoveryTests
{
    [Fact]
    public void AFreshObserverGetsAKeyframe()
    {
        var harness = new ReplicationHarness();

        SnapshotBuildResult result = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.Equal(0u, result.BaselineSequence);
    }

    [Fact]
    public void ABaselineOutsideTheJournalWindowForcesAKeyframe()
    {
        var harness = new ReplicationHarness(journalCapacity: 2);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        for (var tick = 0; tick < 4; tick++)
        {
            harness.Advance();
        }

        SnapshotBuildResult result = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.True(result.IsKeyframe);
    }

    [Fact]
    public void AnAbortedTickInvalidatesTheBaseline()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Zone.BeginTick(harness.Zone.Tick.Next, harness.Content);
        harness.Zone.AbortTick();

        SnapshotBuildResult result = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
    }

    [Fact]
    public void AKeyframeIsRetriedUntilTheClientAcknowledgesIt()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult first = harness.Tick();
        Assert.Equal(SnapshotBuildStatus.Keyframe, first.Status);

        SnapshotBuildResult second = harness.Tick();
        SnapshotBuildResult third = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, second.Status);
        Assert.Equal(SnapshotBuildStatus.Keyframe, third.Status);
        Assert.NotEqual(first.SnapshotSequence, second.SnapshotSequence);
        Assert.NotEqual(second.SnapshotSequence, third.SnapshotSequence);

        harness.Ack(third.SnapshotSequence);
        SnapshotBuildResult delta = harness.Tick();
        Assert.Equal(SnapshotBuildStatus.Delta, delta.Status);
        Assert.Equal(third.SnapshotSequence, delta.BaselineSequence);
    }

    [Fact]
    public void AKeyframeRequestIsAnsweredWithOneKeyframeResponsePayload()
    {
        var harness = new ReplicationHarness();
        _ = harness.Tick();

        byte[] request = EncodeKeyframeRequest(ReplicationTestKit.ZoneId, 0);
        KeyframeResponseResult result = harness.Builder.BuildKeyframeResponse(harness.Observer, request);

        Assert.True(result.Success, result.Detail);
        Assert.NotEqual(0u, result.SnapshotSequence);

        // The response is the generated message 10 payload; the W5-D keyframe codec reads the same
        // layout (uuid, u32 sequence, u32 length, payload), which is the ADR-039a one-payload rule.
        KeyframeResponseReadResult decoded = KeyframeCodec.ReadResponse(
            new ReadOnlySequence<byte>(result.Payload));
        Assert.True(decoded.Success);
        Assert.Equal(ReplicationTestKit.ZoneId, decoded.Response.Zone);
        Assert.Equal(result.SnapshotSequence, decoded.Response.SnapshotSequence);

        SnapshotReadResult snapshot = SnapshotCodec.Read(
            new ReadOnlySequence<byte>(decoded.Response.Payload));
        Assert.True(snapshot.Success);
        Assert.True((snapshot.Header.Flags & SnapshotFlags.Keyframe) != 0);
        Assert.Single(snapshot.Spawns);
        Assert.Empty(snapshot.Updates);
        Assert.Empty(snapshot.Despawns);
    }

    [Fact]
    public void AKeyframeRequestForAnotherZoneIsAStructuredError()
    {
        var harness = new ReplicationHarness();
        byte[] request = EncodeKeyframeRequest(
            new CryBits.Core.Ids.ZoneId(Guid.Parse("dededede-0000-0000-0000-000000000000")),
            0);

        KeyframeResponseResult result = harness.Builder.BuildKeyframeResponse(harness.Observer, request);

        Assert.False(result.Success);
        Assert.Equal(KeyframeResponseErrorCode.ZoneMismatch, result.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));
    }

    [Fact]
    public void AMalformedKeyframeRequestIsAStructuredError()
    {
        var harness = new ReplicationHarness();

        KeyframeResponseResult result = harness.Builder.BuildKeyframeResponse(harness.Observer, [0x01, 0x02]);

        Assert.False(result.Success);
        Assert.Equal(KeyframeResponseErrorCode.MalformedRequest, result.ErrorCode);
    }

    [Fact]
    public void TheBaselineResetsToTheAcknowledgedKeyframe()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(ReplicationTestKit.ZoneId, 0);
        KeyframeResponseResult response = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(response.Success);

        harness.Ack(response.SnapshotSequence);
        SnapshotBuildResult delta = harness.Tick();

        Assert.True(harness.Builder.TryGetLedger(harness.Session, out var ledger));
        Assert.True(ledger.HasBaseline);
        Assert.Single(ledger.Known);
        Assert.Equal(SnapshotBuildStatus.Delta, delta.Status);
        Assert.Equal(response.SnapshotSequence, delta.BaselineSequence);
        Assert.Equal(0, delta.SpawnCount);
    }

    [Fact]
    public void AnAcknowledgedAckOfASnapshotTheServerNeverBuiltResynchronizes()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.State.AcknowledgeSnapshot(first.SnapshotSequence + 100);
        harness.Sync();

        SnapshotBuildResult result = harness.Builder.Build(harness.Observer);

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
    }

    [Fact]
    public void ARepeatKeyframeRequestInsideTheIntervalReplaysTheCachedPayload()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(ReplicationTestKit.ZoneId, 0);

        KeyframeResponseResult first = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        KeyframeResponseResult second = harness.Builder.BuildKeyframeResponse(harness.Observer, request);

        // A benign retry is answered, not rejected: the exact bytes of the first response come back, so
        // the client receives a complete keyframe and the server performs no encoding.
        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.True(second.Replayed);
        Assert.True(second.AlreadySentThisTick);
        Assert.Equal(first.SnapshotSequence, second.SnapshotSequence);
        Assert.Equal(first.Payload.ToArray(), second.Payload.ToArray());

        // A retry on a later tick inside the window or while the keyframe is outstanding is also suppressed.
        harness.Advance();
        KeyframeResponseResult third = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(third.Success);
        Assert.True(third.Replayed);
        Assert.True(third.AlreadySentThisTick);
        Assert.Equal(first.Payload.ToArray(), third.Payload.ToArray());

        // Only the first request encoded and recorded a keyframe.
        Assert.True(harness.Builder.TryGetLedger(harness.Session, out var ledger));
        Assert.Equal(1, ledger.Backlog);
        Assert.Equal(2u, ledger.NextSequence);
    }

    [Fact]
    public void AKeyframeRequestIsAnsweredAgainAfterTheInterval()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(ReplicationTestKit.ZoneId, 0);

        KeyframeResponseResult first = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(first.Success);
        harness.Ack(first.SnapshotSequence);

        for (var tick = 0; tick < harness.Builder.FlowPolicy.KeyframeMinIntervalTicks; tick++)
        {
            harness.Advance();
        }

        harness.Sync();
        KeyframeResponseResult second = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(second.Success);
        Assert.True(second.SnapshotSequence > first.SnapshotSequence);
    }

    [Fact]
    public void AnInvariantKeyframeIsNotRecordedAndStaysOnTheKeyframePath()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        EntityHandle broken = harness.Zone.World.Create(CryBits.Core.Ids.EntityKey.New());
        _ = harness.Zone.World.Add(broken, ReplicationTestKit.Place(11, 10));
        _ = harness.Zone.World.Add(
            broken,
            new CryBits.Contracts.Components.NpcState(
                ReplicationTestKit.NpcId,
                CryBits.Core.Ids.EntityHandle.None,
                0,
                0));
        ReplicationTestKit.Index(harness.Zone, broken);
        harness.Sync();
        byte[] request = EncodeKeyframeRequest(ReplicationTestKit.ZoneId, 0);

        KeyframeResponseResult response = harness.Builder.BuildKeyframeResponse(harness.Observer, request);

        Assert.False(response.Success);
        Assert.Equal(KeyframeResponseErrorCode.Invariant, response.ErrorCode);

        Assert.True(harness.Builder.TryGetLedger(harness.Session, out var ledger));
        Assert.Equal(0, ledger.Backlog);
        Assert.False(ledger.HasBaseline);

        // The failed response must not have advanced the baseline, so the next build still keyframes
        // instead of sending a delta the client cannot apply.
        harness.Zone.BeginTick(new CryBits.Core.Time.Tick(harness.Zone.Tick.Value + 1), harness.Content);
        ReplicationTestKit.Despawn(harness.Zone, broken);
        harness.Zone.EndTick();
        harness.Sync();
        Assert.Equal(0, ledger.Backlog);

        SnapshotBuildResult next = harness.Builder.Build(harness.Observer);
        Assert.Equal(SnapshotBuildStatus.Keyframe, next.Status);
    }

    [Fact]
    public void AnOversizeKeyframeIsNotRecorded()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        var builder = new SnapshotBuilder(harness.Zone, maxKeyframeResponseBytes: 128);
        byte[] request = EncodeKeyframeRequest(ReplicationTestKit.ZoneId, 0);

        KeyframeResponseResult response = builder.BuildKeyframeResponse(harness.Observer, request);

        Assert.False(response.Success);
        Assert.Equal(KeyframeResponseErrorCode.OversizeKeyframe, response.ErrorCode);
        Assert.True(builder.TryGetLedger(harness.Session, out var ledger));
        Assert.Equal(0, ledger.Backlog);
        Assert.False(ledger.HasBaseline);

        // The refused response released no baseline, so the observer is still on the keyframe path.
        SnapshotBuildResult next = builder.Build(harness.Observer);
        Assert.Equal(SnapshotBuildStatus.Keyframe, next.Status);
        Assert.True(next.Payload.Length > 128);
    }

    private static byte[] EncodeKeyframeRequest(CryBits.Core.Ids.ZoneId zone, uint lastSequence)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var request = new WireKeyframeRequest(zone.Value, lastSequence);
        Assert.True(MessageRegistry.TryWrite(MessageIds.KeyframeRequest, request, buffer));
        return buffer.WrittenSpan.ToArray();
    }
}
