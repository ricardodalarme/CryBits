using CryBits.Client.Replication;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>
/// Keyframe recovery and alias liveness: the paths that must not loop or storm.
/// </summary>
public sealed class ReplicaRecoveryTests
{
    [Fact]
    public void SelfInvalidation_ForcesAKeyframeAndTheNextSnapshotApplies()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var key = SnapshotFactory.NewKey(0x71);
        sync.Apply(
            Decode(SnapshotFactory.Encode(1, keyframe: true, spawns: [SnapshotFactory.PlayerSpawn(7, key, 1, 1)]))
        );

        // An update for an alias the server never announced invalidates the client's own state.
        var invalid = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    updates: [SnapshotFactory.Update(99, ReplicaComponentMask.Vitals(1, 1, 1, 1))]
                )
            )
        );

        Assert.True(invalid.RequiresKeyframe);
        Assert.NotNull(invalid.KeyframeRequest);

        // The real server-side policy answers a zero request with a keyframe. This is the loop the client
        // must never enter: a covered last-applied sequence would be answered with a delta it refuses.
        var decision = KeyframePolicy.Decide(
            invalid.KeyframeRequest.Value,
            journalFloorSequence: 1,
            currentSnapshotSequence: 2
        );

        Assert.True(decision.SendKeyframe);

        var recovered = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    3,
                    keyframe: true,
                    spawns:
                    [
                        SnapshotFactory.PlayerSpawn(7, key, 1, 1),
                        SnapshotFactory.PlayerSpawn(8, SnapshotFactory.NewKey(0x72), 5, 5),
                    ]
                )
            )
        );

        Assert.True(recovered.Applied);
        Assert.Equal(3u, world.LastSnapshotSequence);
        Assert.Equal(2, world.Count);
        Assert.Equal(2, sync.AliasCount);
    }

    [Fact]
    public void InvalidatedClient_DeltaBeforeTheKeyframe_StillRequestsZeroAndRecovers()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var key = SnapshotFactory.NewKey(0x61);
        sync.Apply(
            Decode(SnapshotFactory.Encode(1, keyframe: true, spawns: [SnapshotFactory.PlayerSpawn(7, key, 1, 1)]))
        );

        // An unknown alias invalidates the client's derived state: the baseline rolls back to zero while
        // the replica keeps the last applied sequence for interpolation.
        var invalid = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    updates: [SnapshotFactory.Update(99, ReplicaComponentMask.Vitals(1, 1, 1, 1))]
                )
            )
        );

        Assert.True(invalid.RequiresKeyframe);
        Assert.Equal(0u, invalid.KeyframeRequest!.Value.LastSnapshotSequence);
        Assert.Equal(0u, sync.BaselineSequence);
        Assert.Equal(1u, world.LastSnapshotSequence);

        // The keyframe has not arrived yet, so the server's next delta is encoded against sequence 1.
        // The baseline is zero: requesting the world's last sequence would let the server answer with a
        // delta from 1, which this client refuses again - the B1 keyframe-request loop.
        var raced = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    3,
                    baselineSequence: 1,
                    updates: [SnapshotFactory.Update(7, ReplicaComponentMask.Vitals(5, 5, 100, 50))]
                )
            )
        );

        Assert.True(raced.RequiresKeyframe);
        Assert.NotNull(raced.KeyframeRequest);
        Assert.Equal(0u, raced.KeyframeRequest.Value.LastSnapshotSequence);

        var decision = KeyframePolicy.Decide(
            raced.KeyframeRequest.Value,
            journalFloorSequence: 1,
            currentSnapshotSequence: 3
        );

        Assert.True(decision.SendKeyframe);

        var recovered = sync.Apply(
            Decode(SnapshotFactory.Encode(4, keyframe: true, spawns: [SnapshotFactory.PlayerSpawn(7, key, 1, 1)]))
        );

        Assert.True(recovered.Applied);
        Assert.Equal(4u, world.LastSnapshotSequence);
        Assert.Equal(1, world.Count);
        Assert.Equal(1, sync.AliasCount);
    }

    [Fact]
    public void BaselineGap_AsksForADeltaAgainstTheAppliedSequenceAndAppliesIt()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x81), 1, 1)]
                )
            )
        );

        // A gap: the server encoded against snapshot 2, which the client never applied.
        var gap = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    3,
                    baselineSequence: 2,
                    updates: [SnapshotFactory.Update(7, ReplicaComponentMask.Vitals(5, 5, 100, 50))]
                )
            )
        );

        Assert.True(gap.RequiresKeyframe);
        Assert.NotNull(gap.KeyframeRequest);
        Assert.Equal(1u, gap.KeyframeRequest.Value.LastSnapshotSequence);

        var decision = KeyframePolicy.Decide(
            gap.KeyframeRequest.Value,
            journalFloorSequence: 1,
            currentSnapshotSequence: 3
        );

        // A covered baseline is still recoverable with a delta, which is cheaper and keeps the client on
        // the normal path.
        Assert.False(decision.SendKeyframe);
        Assert.Equal(1u, decision.BaselineSequence);

        var recovered = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    4,
                    baselineSequence: decision.BaselineSequence,
                    updates: [SnapshotFactory.Update(7, ReplicaComponentMask.Vitals(5, 5, 100, 50))]
                )
            )
        );

        Assert.True(recovered.Applied);
        world.TryGet(SnapshotFactory.NewKey(0x81), out var entity);
        Assert.Equal(new Gameplay.Shared.Vitals.VitalPools(5, 5, 100, 50), entity!.Vitals);
    }

    [Fact]
    public void UnrenderableSpawn_KeepsTheAliasLiveSoLaterRecordsAreTolerated()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var key = SnapshotFactory.NewKey(0x91);

        // The Position body is a body this build cannot decode, so the entity is not renderable, yet the
        // server has bound the alias and will keep addressing it.
        var spawned = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.Spawn(7, key, EntityKind.Player, CorruptComponents())]
                )
            )
        );

        Assert.True(spawned.Applied);
        Assert.Equal(1, spawned.DroppedSpawns);
        Assert.Equal(0, world.Count);
        Assert.Equal(1, sync.AliasCount);
        Assert.True(world.IsKnownAlias(new WireEntityId(7)));

        var updated = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    updates: [SnapshotFactory.Update(7, ReplicaComponentMask.Vitals(5, 5, 100, 50))]
                )
            )
        );

        Assert.True(updated.Applied);
        Assert.Equal(1, updated.IgnoredUpdates);
        Assert.Null(updated.KeyframeRequest);

        var despawned = sync.Apply(
            Decode(SnapshotFactory.Encode(3, baselineSequence: 2, despawns: [SnapshotFactory.Despawn(7)]))
        );

        Assert.True(despawned.Applied);
        Assert.Equal(0, despawned.Despawned);
        Assert.Equal(0, sync.AliasCount);
        Assert.False(world.IsKnownAlias(new WireEntityId(7)));
    }

    [Fact]
    public void KeyframeDespawnForAnUnknownAlias_IsIgnoredAndTheKeyframeApplies()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var key = SnapshotFactory.NewKey(0xA1);
        sync.Apply(
            Decode(SnapshotFactory.Encode(1, keyframe: true, spawns: [SnapshotFactory.PlayerSpawn(7, key, 1, 1)]))
        );

        var result = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    5,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(8, SnapshotFactory.NewKey(0xA2), 3, 3)],
                    despawns: [SnapshotFactory.Despawn(99)]
                )
            )
        );

        Assert.True(result.Applied);
        Assert.Equal(5u, world.LastSnapshotSequence);
        Assert.Equal(1, world.Count);
        Assert.Equal(1, sync.AliasCount);
        Assert.False(world.TryGet(key, out _));
    }

    [Fact]
    public void DeltaSpawnForALiveKeyUnderANewAlias_IsRejectedUntilTheOldAliasIsDespawned()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var key = SnapshotFactory.NewKey(0xB1);
        sync.Apply(
            Decode(SnapshotFactory.Encode(1, keyframe: true, spawns: [SnapshotFactory.PlayerSpawn(7, key, 1, 1)]))
        );

        var rejected = sync.Apply(
            Decode(SnapshotFactory.Encode(2, baselineSequence: 1, spawns: [SnapshotFactory.PlayerSpawn(21, key, 4, 4)]))
        );

        Assert.True(rejected.RequiresKeyframe);
        Assert.NotNull(rejected.KeyframeRequest);
        Assert.Equal(1, sync.AliasCount);
        Assert.True(world.TryGet(new WireEntityId(7), out var entity));
        Assert.Equal(new Core.Math.TilePosition(1, 1), entity!.Position.Tile);
        Assert.True(world.TryGet(key, out var byKey));
        Assert.Equal(new WireEntityId(7), byKey!.WireId);

        // The violation rolled the baseline back, so the client is resynchronized by a keyframe first.
        Assert.True(
            sync.Apply(
                Decode(SnapshotFactory.Encode(3, keyframe: true, spawns: [SnapshotFactory.PlayerSpawn(7, key, 1, 1)]))
            ).Applied
        );

        // The same identity may move to a new alias when the snapshot despawns the old alias.
        var accepted = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    4,
                    baselineSequence: 3,
                    spawns: [SnapshotFactory.PlayerSpawn(21, key, 4, 4)],
                    despawns: [SnapshotFactory.Despawn(7)]
                )
            )
        );

        Assert.True(accepted.Applied);
        Assert.Equal(1, sync.AliasCount);
        Assert.Same(entity, byKey);
        Assert.Equal(new WireEntityId(21), byKey!.WireId);
        Assert.True(world.TryGet(key, out var rebound));
        Assert.Same(entity, rebound);
    }

    [Fact]
    public void RespawnInALaterSnapshot_IsANewInstanceResolvedByKey()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var key = SnapshotFactory.NewKey(0xB8);
        sync.Apply(
            Decode(SnapshotFactory.Encode(1, keyframe: true, spawns: [SnapshotFactory.PlayerSpawn(7, key, 1, 1)]))
        );
        world.TryGet(key, out var original);

        sync.Apply(Decode(SnapshotFactory.Encode(2, baselineSequence: 1, despawns: [SnapshotFactory.Despawn(7)])));
        Assert.False(world.TryGet(key, out _));

        // A respawn in a later snapshot is a new instance: the UI must re-resolve by key each frame rather
        // than cache an instance or an alias.
        Assert.True(
            sync.Apply(
                Decode(
                    SnapshotFactory.Encode(3, baselineSequence: 2, spawns: [SnapshotFactory.PlayerSpawn(21, key, 4, 4)])
                )
            ).Applied
        );

        Assert.True(world.TryGet(key, out var respawned));
        Assert.NotSame(original, respawned);
        Assert.Equal(new WireEntityId(21), respawned!.WireId);
        Assert.False(world.TryGet(new WireEntityId(7), out _));
    }

    [Fact]
    public void DeltaSpawnRebindingALiveAlias_IsRejected()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0xC1), 1, 1)]
                )
            )
        );

        var rejected = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0xC2), 2, 2)]
                )
            )
        );

        Assert.True(rejected.RequiresKeyframe);
        Assert.Equal(1, sync.AliasCount);
        world.TryGet(new WireEntityId(7), out var entity);
        Assert.Equal(SnapshotFactory.NewKey(0xC1), entity!.Key);
    }

    [Fact]
    public void ADeltaOfAnotherZoneIsRejectedAndAKeyframeMovesTheReplicaThere()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var otherZone = new ZoneId(Guid.Parse("99999999-9999-4999-8999-999999999999"));

        var result = sync.Apply(Decode(SnapshotFactory.Encode(1, keyframe: false, zone: otherZone)));

        Assert.True(result.ZoneMismatch);
        Assert.True(result.RequiresKeyframe);

        // The zone is checked before the baseline. The result is actionable: a zero request, which the
        // policy always answers with a keyframe, instead of RequiresKeyframe with no request.
        Assert.NotNull(result.KeyframeRequest);
        Assert.Equal(SnapshotFactory.Zone, result.KeyframeRequest.Value.Zone);
        Assert.Equal(0u, result.KeyframeRequest.Value.LastSnapshotSequence);
        Assert.True(KeyframePolicy.Decide(result.KeyframeRequest.Value, 0, 10).SendKeyframe);

        Assert.Equal(0, world.Count);
        Assert.Equal(0, sync.AliasCount);

        // A keyframe of another zone is a warp: every derived table is reset and the replica follows.
        Assert.True(
            sync.Apply(
                Decode(
                    SnapshotFactory.Encode(
                        1,
                        keyframe: true,
                        spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0xD1), 1, 1)],
                        zone: otherZone
                    )
                )
            ).Applied
        );
        Assert.Equal(otherZone, sync.Zone);
    }

    [Fact]
    public void AStaleKeyframeResponseForThePreviousZoneDoesNotSwitchTheClientBack()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var otherZone = new ZoneId(Guid.Parse("99999999-9999-4999-8999-999999999999"));
        var warpKey = SnapshotFactory.NewKey(0xD2);

        // The snapshot channel announces the warp with a keyframe of the new zone.
        Assert.True(
            sync.Apply(
                Decode(
                    SnapshotFactory.Encode(
                        1,
                        keyframe: true,
                        spawns: [SnapshotFactory.PlayerSpawn(7, warpKey, 1, 1)],
                        zone: otherZone
                    )
                )
            ).Applied
        );
        Assert.Equal(otherZone, sync.Zone);

        // A stale keyframe response for the zone the client left arrives after the warp snapshot.
        var stale = sync.ApplyKeyframeResponse(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0xD1), 9, 9)]
                )
            )
        );

        Assert.True(stale.ZoneMismatch);
        Assert.True(stale.RequiresKeyframe);
        Assert.NotNull(stale.KeyframeRequest);
        Assert.Equal(otherZone, stale.KeyframeRequest!.Value.Zone);
        Assert.Equal(otherZone, sync.Zone);
        Assert.Equal(1, world.Count);
        Assert.Equal(1, sync.AliasCount);
        Assert.True(world.TryGet(warpKey, out _));
    }

    [Fact]
    public void SnapshotResult_CarriesTheTickAckKeyframeAndLocalPlacement()
    {
        var local = SnapshotFactory.NewKey(0xE1);
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: local);

        var result = sync.Apply(
            Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    ackInputSequence: 12,
                    serverTick: 4242,
                    spawns: [SnapshotFactory.PlayerSpawn(7, local, 2, 3)]
                )
            )
        );

        Assert.True(result.Applied);
        Assert.Equal(4242ul, result.ServerTick);
        Assert.Equal(12u, result.AckInputSequence);
        Assert.True(result.Keyframe);
        Assert.NotNull(result.LocalPlayer);
        Assert.Equal(new Core.Math.TilePosition(2, 3), result.LocalPlayer!.Value.Position.Tile);
        Assert.NotNull(result.LocalPlayer.Value.Movement);
        Assert.False(result.LocalPlayer.Value.Movement!.Value.Moving);
    }

    private static byte[] CorruptComponents()
    {
        // A player spawn needs the full required mask, but the position body is too short to decode.
        return SnapshotFactory.Set(
            (ComponentId.Position, [0x01, 0x02]),
            (ComponentId.Movement, SnapshotFactory.Movement()),
            (
                RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                SnapshotFactory.Vitals(100, 50, 100, 50)
            ),
            (RpgShared.Model.Components.NumberOf<Appearance>(), SnapshotFactory.Appearance(Guid.Empty, 0, 0, 0, 0)),
            (RpgShared.Model.Components.NumberOf<PlayerProfile>(), [0x01])
        );
    }

    private static SnapshotReadResult Decode(byte[] payload) => SnapshotFactory.Decode(payload);
}
