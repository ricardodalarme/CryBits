using CryBits.Client.Replication;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>
/// The snapshot pipeline order: baseline, then alias table, then replica.
/// </summary>
public sealed class ReplicaSynchronizerTests
{
    [Fact]
    public void Apply_KeyframeThenDelta_AdvancesBaselineAndAliases()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);

        var first = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                )
            )
        );

        Assert.True(first.Applied);
        Assert.Equal(1, first.Spawned);
        Assert.Equal(1, world.Count);
        Assert.Equal(1, sync.AliasCount);
        Assert.Equal(1u, sync.BaselineSequence);

        var second = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    spawns: [SnapshotFactory.PlayerSpawn(8, SnapshotFactory.NewKey(0x02), 2, 2)],
                    updates: [SnapshotFactory.Update(7, ReplicaComponentMask.Vitals(10, 1, 100, 40))]
                )
            )
        );

        Assert.True(second.Applied);
        Assert.Equal(2u, sync.BaselineSequence);
        Assert.Equal(2, sync.AliasCount);
        Assert.Equal(2, world.Count);
        world.TryGet(SnapshotFactory.NewKey(0x01), out var entity);
        Assert.Equal(new Gameplay.Shared.Vitals.VitalPools(10, 1, 100, 40), entity!.Vitals);
    }

    [Fact]
    public void Apply_SupersededSnapshot_DoesNotMutateAliasesOrReplica()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                )
            )
        );
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    spawns: [SnapshotFactory.PlayerSpawn(8, SnapshotFactory.NewKey(0x02), 2, 2)]
                )
            )
        );

        // A retransmit of snapshot 2 also carries a spawn for a fresh alias. It must not bind it.
        var retransmit = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    spawns: [SnapshotFactory.PlayerSpawn(9, SnapshotFactory.NewKey(0x03), 3, 3)]
                )
            )
        );

        Assert.True(retransmit.Superseded);
        Assert.Null(retransmit.KeyframeRequest);
        Assert.Equal(2u, world.LastSnapshotSequence);
        Assert.Equal(2u, sync.BaselineSequence);
        Assert.Equal(2, sync.AliasCount);
        Assert.Equal(2, world.Count);
        Assert.False(world.TryGet(SnapshotFactory.NewKey(0x03), out _));
    }

    [Fact]
    public void Apply_DeltaWithoutBaseline_RequestsAKeyframe()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);

        var result = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    4,
                    baselineSequence: 3,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                )
            )
        );

        Assert.True(result.RequiresKeyframe);
        Assert.NotNull(result.KeyframeRequest);
        Assert.Equal(SnapshotFactory.Zone, result.KeyframeRequest.Value.Zone);
        Assert.Equal(0u, result.KeyframeRequest.Value.LastSnapshotSequence);
        Assert.Equal(0, world.Count);
        Assert.Equal(0, sync.AliasCount);
    }

    [Fact]
    public void Apply_UpdateForUnboundAlias_DropsSnapshotAndRequestsKeyframe()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                )
            )
        );

        var result = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    updates: [SnapshotFactory.Update(99, ReplicaComponentMask.Vitals(1, 1, 1, 1))]
                )
            )
        );

        Assert.True(result.RequiresKeyframe);
        Assert.NotNull(result.KeyframeRequest);

        // A self-invalidation must ask for sequence zero: KeyframePolicy always answers that with a
        // keyframe, while the applied sequence could still be covered and answered with a delta the client
        // would refuse again.
        Assert.Equal(0u, result.KeyframeRequest.Value.LastSnapshotSequence);
        Assert.Equal(1u, world.LastSnapshotSequence);
        Assert.Equal(1, sync.AliasCount);
        world.TryGet(SnapshotFactory.NewKey(0x01), out var entity);
        Assert.Equal(new Gameplay.Shared.Vitals.VitalPools(100, 50, 100, 50), entity!.Vitals);

        // The baseline was reset by the violation, so the next delta is refused until a keyframe.
        var next = sync.Apply(Decode(SnapshotFactory.Encode(3, baselineSequence: 2)));
        Assert.True(next.RequiresKeyframe);
    }

    [Fact]
    public void Apply_DecodeFailure_RequestsAKeyframe()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                )
            )
        );

        var result = sync.Apply(SnapshotFactory.Decode([0xFF, 0xFF, 0xFF]));

        Assert.True(result.RequiresKeyframe);
        Assert.NotNull(result.KeyframeRequest);
        Assert.Equal(1, world.Count);
    }

    [Fact]
    public void Apply_Keyframe_ReplacesLiveSetAndAliases()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns:
                    [
                        SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1),
                        SnapshotFactory.PlayerSpawn(8, SnapshotFactory.NewKey(0x02), 2, 2),
                    ]
                )
            )
        );

        var result = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    5,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(30, SnapshotFactory.NewKey(0x03), 3, 3)]
                )
            )
        );

        Assert.True(result.Applied);
        Assert.Equal(1, sync.AliasCount);
        Assert.Equal(1, world.Count);
        Assert.False(world.TryGet(SnapshotFactory.NewKey(0x01), out _));
        Assert.True(world.TryGet(SnapshotFactory.NewKey(0x03), out _));
    }

    [Fact]
    public void Apply_StaleKeyframe_DoesNotResetTheReplica()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                )
            )
        );
        sync.Apply(Decode(SnapshotFactory.Encode(4, baselineSequence: 1)));

        var result = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(30, SnapshotFactory.NewKey(0x03), 3, 3)]
                )
            )
        );

        Assert.True(result.Superseded);
        Assert.Equal(1, sync.AliasCount);
        Assert.True(world.TryGet(SnapshotFactory.NewKey(0x01), out _));
    }

    [Fact]
    public void Apply_DespawnThenSpawn_UpdatesBothIndexes()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                )
            )
        );

        var result = sync.Apply(
            Decode(SnapshotFactory.Encode(2, baselineSequence: 1, despawns: [SnapshotFactory.Despawn(7)]))
        );

        Assert.True(result.Applied);
        Assert.Equal(1, result.Despawned);
        Assert.Equal(0, world.Count);
        Assert.Equal(0, sync.AliasCount);
    }

    [Fact]
    public void Apply_DeltaFromAnOlderBaseline_ToleratesWhatItRepeats()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                )
            )
        );
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    spawns: [SnapshotFactory.PlayerSpawn(8, SnapshotFactory.NewKey(0x02), 2, 2)],
                    despawns: [SnapshotFactory.Despawn(7)]
                )
            )
        );

        // The server has not heard about snapshot 2, so snapshot 3 says it all again.
        var result = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    3,
                    baselineSequence: 1,
                    spawns: [SnapshotFactory.PlayerSpawn(8, SnapshotFactory.NewKey(0x02), 3, 3)],
                    despawns: [SnapshotFactory.Despawn(7)]
                )
            )
        );

        Assert.True(result.Applied);
        Assert.Equal(0, result.Spawned);
        Assert.Equal(1, world.Count);
        Assert.Equal(1, sync.AliasCount);
        Assert.Equal(3u, sync.BaselineSequence);
    }

    [Fact]
    public void Reset_ClearsEveryDerivedTable()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                )
            )
        );

        sync.Reset();

        Assert.Equal(0, world.Count);
        Assert.Equal(0, sync.AliasCount);
        Assert.Equal(0u, sync.BaselineSequence);
    }

    [Fact]
    public void Apply_TracksTheMapNamedByTheSnapshot()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var firstMap = new Core.Ids.MapId(Guid.Parse("11111111-1111-4111-8111-111111111111"));
        var secondMap = new Core.Ids.MapId(Guid.Parse("22222222-2222-4222-8222-222222222222"));

        Assert.True(
            sync.Apply(
                Decode(
                    SnapshotFactory.Encode(
                        1,
                        keyframe: true,
                        map: firstMap,
                        spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x01), 1, 1)]
                    )
                )
            ).Applied
        );
        Assert.Equal(firstMap, world.CurrentMap);

        Assert.True(
            sync.Apply(
                Decode(
                    SnapshotFactory.Encode(
                        2,
                        baselineSequence: 1,
                        map: secondMap,
                        updates: [SnapshotFactory.Update(7, ReplicaComponentMask.Vitals(10, 1, 100, 40))]
                    )
                )
            ).Applied
        );
        Assert.Equal(secondMap, world.CurrentMap);
    }

    private static SnapshotReadResult Decode(byte[] payload) => SnapshotFactory.Decode(payload);
}
