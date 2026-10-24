using CryBits.Core.Ids;
using CryBits.Protocol.Snapshots;
using CryBits.Server.Replication;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Pins the ADR-039a delivery rule: one coalesced transport payload is one complete snapshot, and a
/// snapshot at the configured ceiling is never fragmented.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class SnapshotPayloadTests
{
    [Fact]
    public void ASnapshotAtTheConfiguredCeilingIsOnePayloadThatThePeerDecodes()
    {
        const int ceiling = 4096;
        var options = new SnapshotCodecOptions(
            ceiling,
            SnapshotCodecOptions.MaxEntitiesPerSectionDefault,
            SnapshotCodecOptions.MaxComponentsPerEntityDefault,
            SnapshotSpawnPolicy.Default);

        var harness = new ReplicationHarness(
            radiusChunks: 2,
            budget: new SnapshotBandwidthPolicy(ceiling, ceiling));
        var builder = new SnapshotBuilder(harness.Zone, codecOptions: options);

        for (var index = 0; index < 200; index++)
        {
            _ = ReplicationTestKit.NewNpc(harness.Zone, 8 + (index % 48), 6 + (index / 48));
        }

        harness.Sync();
        SnapshotBuildResult result = builder.Build(harness.Observer);

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.True(result.DeferredCount > 0, "the budget must starve some spawns for the ceiling to be meaningful");
        Assert.True(result.Payload.Length <= ceiling);

        // One payload, one snapshot: the receiver applies it with the plain snapshot codec, never with a
        // reassembler, because the coalesced lane would replace a fragment before its set completed.
        var payload = new System.Buffers.ReadOnlySequence<byte>(result.Payload);
        SnapshotReadResult decoded = SnapshotCodec.Read(payload, options);

        Assert.True(decoded.Success);
        Assert.Equal(result.SpawnCount, decoded.Spawns.Count);
        Assert.Equal(result.SnapshotSequence, decoded.Header.SnapshotSequence);
        Assert.True((decoded.Header.Flags & SnapshotFlags.Keyframe) != 0);
        Assert.True((decoded.Header.Flags & SnapshotFlags.Fragment) == 0);
    }

    [Fact]
    public void AStaticObserverStaysOnDeltasForever()
    {
        var harness = new ReplicationHarness();

        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        // The journal retains 256 frames. A static world must not force a keyframe when the window
        // slides, because the client already holds every entity's state.
        for (var tick = 0; tick < 300; tick++)
        {
            SnapshotBuildResult delta = harness.Tick();
            Assert.Equal(SnapshotBuildStatus.Delta, delta.Status);
            harness.Ack(delta.SnapshotSequence);
        }
    }

    [Fact]
    public void ADeltaIsOnePayloadToo()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        SnapshotBuildResult delta = harness.Tick(zone =>
        {
            var handles = new List<CryBits.Core.Ids.EntityHandle>();
            foreach (CryBits.Core.Ids.EntityHandle handle in zone.World.Entities.Alive())
            {
                handles.Add(handle);
            }

            foreach (CryBits.Core.Ids.EntityHandle handle in handles)
            {
                if (zone.World.Has<CryBits.Simulation.Contracts.Components.NpcState>(handle))
                {
                    ReplicationTestKit.Move(zone, handle, 11, 12);
                }
            }
        });

        Assert.Equal(SnapshotBuildStatus.Delta, delta.Status);
        Assert.False(delta.Payload.IsEmpty);
        Assert.True(delta.Payload.Length < SnapshotCodec.MaxSnapshotBytes);

        var payload = new System.Buffers.ReadOnlySequence<byte>(delta.Payload);
        SnapshotReadResult decoded = SnapshotCodec.Read(payload);
        Assert.True(decoded.Success);
        Assert.True((decoded.Header.Flags & SnapshotFlags.Fragment) == 0);
    }

    [Fact]
    public void AClientAliasTableAcceptsTheWholeServerStream()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var clientAliases = new SnapshotAliasTable();

        // Keyframe first: the client applies it atomically and binds every alias.
        SnapshotBuildResult keyframe = harness.Tick();
        SnapshotReadResult decodedKeyframe = SnapshotCodec.Read(
            new System.Buffers.ReadOnlySequence<byte>(keyframe.Payload),
            clientAliases);
        Assert.True(decodedKeyframe.Success);
        clientAliases.Apply(decodedKeyframe);
        Assert.Equal(keyframe.SpawnCount, clientAliases.Count);
        harness.Ack(keyframe.SnapshotSequence);

        // A delta with a move, a spawn, and a despawn must validate against the applied bindings.
        EntityHandle doomed = ReplicationTestKit.NewGroundItem(harness.Zone, 13, 10);
        SnapshotBuildResult spawnAndUpdate = harness.Tick(zone =>
        {
            ReplicationTestKit.Move(zone, npc, 12, 11);
            ReplicationTestKit.Despawn(zone, doomed);
        });
        SnapshotReadResult decodedDelta = SnapshotCodec.Read(
            new System.Buffers.ReadOnlySequence<byte>(spawnAndUpdate.Payload),
            clientAliases);
        Assert.True(decodedDelta.Success, decodedDelta.Error?.ToString());
        clientAliases.Apply(decodedDelta);

        Assert.Equal(keyframe.SpawnCount + 1 - 1, clientAliases.Count);
        Assert.True(clientAliases.TryGet(harness.AliasOf(npc), out EntityKey bound));
        Assert.Equal(harness.Zone.World.Entities.Key(npc), bound);
    }

    [Fact]
    public void ASnapshotIsNeverSplitAcrossPayloads()
    {
        var harness = new ReplicationHarness();
        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new NoopFrames(), transport);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 9, 9);

        SnapshotBuildResult result = harness.Tick();

        Assert.True(sender.SendAsync(result, TestContext.Current.CancellationToken).IsCompletedSuccessfully);
        Assert.Single(transport.Sent);
        Assert.Equal(result.Payload.Length, transport.Sent[0].Payload.Length);
    }

    /// <summary>A frame seam that records nothing, for tests that only exercise the snapshot lane.</summary>
    private sealed class NoopFrames : CryBits.Server.Sessions.ISessionFrames
    {
        public ValueTask SendProtocolErrorAsync(
            CryBits.Protocol.Errors.ProtocolErrorCode code,
            string detail,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SendAuthResultRefusalAsync(ushort errorCode, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask SendAsync(
            ushort messageId,
            CryBits.Protocol.Messages.MessageChannel channel,
            ReadOnlyMemory<byte> payload,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask CloseAsync(
            CryBits.Server.Sessions.SessionCloseReason reason,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
