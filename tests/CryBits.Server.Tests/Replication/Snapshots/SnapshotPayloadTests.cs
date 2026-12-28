using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication.Snapshots;

namespace CryBits.Server.Tests.Replication.Snapshots;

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
        const int Ceiling = 4096;
        var options = new SnapshotCodecOptions(
            Ceiling,
            SnapshotCodecOptions.MaxEntitiesPerSectionDefault,
            SnapshotCodecOptions.MaxComponentsPerEntityDefault,
            SnapshotSpawnPolicy.Default
        );

        var harness = new ReplicationHarness(radiusChunks: 2, budget: new SnapshotBandwidthPolicy(Ceiling, Ceiling));
        var builder = new SnapshotBuilder(harness.Zone, ReplicationTestKit.Projection(), codecOptions: options);

        for (var index = 0; index < 200; index++)
        {
            _ = ReplicationTestKit.NewNpc(harness.Zone, 8 + (index % 48), 6 + (index / 48));
        }

        harness.Sync();
        var result = builder.Build(harness.Observer);

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.True(result.DeferredCount > 0, "the budget must starve some spawns for the ceiling to be meaningful");
        Assert.True(result.Payload.Length <= Ceiling);

        // One payload, one snapshot: the receiver applies it with the plain snapshot codec, never with a
        // reassembler, because the coalesced lane would replace a fragment before its set completed.
        var payload = new System.Buffers.ReadOnlySequence<byte>(result.Payload);
        var decoded = SnapshotCodec.Read(payload, options);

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

        var first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        // Far longer than any retained window would have been: a static world never forces a keyframe.
        for (var tick = 0; tick < 300; tick++)
        {
            var delta = harness.Tick();
            Assert.Equal(SnapshotBuildStatus.Delta, delta.Status);
            harness.Ack(delta.SnapshotSequence);
        }
    }

    [Fact]
    public void ADeltaIsOnePayloadToo()
    {
        var harness = new ReplicationHarness();
        var first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        var delta = harness.Tick(zone =>
        {
            var handles = new List<EntityHandle>();
            foreach (var handle in zone.World.Entities.Alive())
            {
                handles.Add(handle);
            }

            foreach (var handle in handles)
            {
                if (zone.World.Has<Gameplay.Shared.Ai.NpcState>(handle))
                {
                    ReplicationTestKit.Move(zone, handle, 11, 12);
                }
            }
        });

        Assert.Equal(SnapshotBuildStatus.Delta, delta.Status);
        Assert.False(delta.Payload.IsEmpty);
        Assert.True(delta.Payload.Length < SnapshotCodec.MaxSnapshotBytes);

        var payload = new System.Buffers.ReadOnlySequence<byte>(delta.Payload);
        var decoded = SnapshotCodec.Read(payload);
        Assert.True(decoded.Success);
        Assert.True((decoded.Header.Flags & SnapshotFlags.Fragment) == 0);
    }

    [Fact]
    public void AClientAliasTableAcceptsTheWholeServerStream()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var clientAliases = new SnapshotAliasTable();

        // Keyframe first: the client applies it atomically and binds every alias.
        var keyframe = harness.Tick();
        var decodedKeyframe = SnapshotCodec.Read(
            new System.Buffers.ReadOnlySequence<byte>(keyframe.Payload),
            clientAliases
        );
        Assert.True(decodedKeyframe.Success);
        clientAliases.Apply(decodedKeyframe);
        Assert.Equal(keyframe.SpawnCount, clientAliases.Count);
        harness.Ack(keyframe.SnapshotSequence);

        // A delta with a move, a spawn, and a despawn must validate against the applied bindings.
        var doomed = ReplicationTestKit.NewGroundItem(harness.Zone, 13, 10);
        var spawnAndUpdate = harness.Tick(zone =>
        {
            ReplicationTestKit.Move(zone, npc, 12, 11);
            ReplicationTestKit.Despawn(zone, doomed);
        });
        var decodedDelta = SnapshotCodec.Read(
            new System.Buffers.ReadOnlySequence<byte>(spawnAndUpdate.Payload),
            clientAliases
        );
        Assert.True(decodedDelta.Success, decodedDelta.Error?.ToString());
        clientAliases.Apply(decodedDelta);

        Assert.Equal(keyframe.SpawnCount + 1 - 1, clientAliases.Count);
        Assert.True(clientAliases.TryGet(harness.AliasOf(npc), out var bound));
        Assert.Equal(harness.Zone.World.Entities.Key(npc), bound);
    }

    [Fact]
    public void ASnapshotIsNeverSplitAcrossPayloads()
    {
        var harness = new ReplicationHarness();
        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new NoopFrames(), transport);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 9, 9);

        var result = harness.Tick();

        Assert.True(sender.SendAsync(result, TestContext.Current.CancellationToken).IsCompletedSuccessfully);
        Assert.Single(transport.Sent);
        Assert.Equal(result.Payload.Length, transport.Sent[0].Payload.Length);
    }

    /// <summary>A frame seam that records nothing, for tests that only exercise the snapshot lane.</summary>
    private sealed class NoopFrames : Server.Sessions.ISessionFrames
    {
        public ValueTask SendProtocolErrorAsync(
            Networking.Errors.ProtocolErrorCode code,
            string detail,
            CancellationToken cancellationToken = default
        ) => ValueTask.CompletedTask;

        public ValueTask SendAuthResultRefusalAsync(ushort errorCode, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask SendAsync(
            ushort messageId,
            Networking.Messages.MessageChannel channel,
            ReadOnlyMemory<byte> payload,
            CancellationToken cancellationToken = default
        ) => ValueTask.CompletedTask;

        public ValueTask CloseAsync(
            Server.Sessions.SessionCloseReason reason,
            CancellationToken cancellationToken = default
        ) => ValueTask.CompletedTask;
    }
}
