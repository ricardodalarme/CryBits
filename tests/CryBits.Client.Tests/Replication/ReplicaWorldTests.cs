using CryBits.Client.Replication;
using CryBits.Client.World;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>Replica apply rules: spawn, update, despawn, ordering, and atomicity.</summary>
public sealed class ReplicaWorldTests
{
    private static readonly EntityKey KeyA = SnapshotFactory.NewKey(0xA1);
    private static readonly EntityKey KeyB = SnapshotFactory.NewKey(0xB2);
    private static readonly EntityKey KeyC = SnapshotFactory.NewKey(0xC3);

    [Fact]
    public void Apply_Spawn_IndexesByWireIdAndKey()
    {
        var world = new ReplicaWorld();

        var result = world.Apply(Delta(1, spawns: [Spawn(7, KeyA)]));

        Assert.True(result.Applied);
        Assert.Equal(1, result.Spawned);
        Assert.Equal(1, world.Count);
        Assert.Equal(1u, world.LastSnapshotSequence);
        Assert.True(world.TryGet(new WireEntityId(7), out var byWire));
        Assert.True(world.TryGet(KeyA, out var byKey));
        Assert.Same(byWire, byKey);
        Assert.Equal(new TilePosition(3, 4), byWire.Position.Tile);
        Assert.Equal(new Gameplay.Shared.Vitals.VitalPools(90, 20, 100, 40), byWire.Vitals);
        Assert.Equal(1, byWire.PositionHistory.Count);
    }

    [Fact]
    public void Apply_Spawn_ExposesTheAreaPublicView()
    {
        var world = new ReplicaWorld();
        var view = new AreaView(
            new ContentId<AreaDefinition>(Guid.Parse("a2200000-0000-4000-8000-000000000001")),
            AreaShape.Cone,
            RadiusTiles: 2,
            LengthTiles: 3,
            WidthTiles: 1,
            HeightTiles: 1,
            StartTick: 10,
            WarningUntilTick: 40,
            NextPulseTick: 70,
            PulseIntervalTicks: 30,
            PulsesLeft: 2,
            AreaTargets.Enemies
        );
        var spawn = new ReplicaSpawn(
            new WireEntityId(7),
            KeyA,
            EntityKind.Area,
            ReplicaSets.Of(Position(11, 10)).With(view)
        );

        var result = world.Apply(Keyframe(1, [spawn]));

        Assert.True(result.Applied);
        Assert.True(world.TryGet(KeyA, out var entity));
        Assert.Equal(EntityKind.Area, entity!.Kind);
        Assert.Equal(view, entity.Area);
    }

    [Fact]
    public void Apply_Keyframe_RestoresOwnerFriendlyAreasAfterReconnect()
    {
        var areaKey = SnapshotFactory.NewKey(0xD4);
        var friends = AreaFriends.Empty.With(areaKey);
        var spawn = new ReplicaSpawn(
            new WireEntityId(7),
            KeyA,
            EntityKind.Player,
            ReplicaSets.Of(Position(3, 4)).With(friends)
        );
        var world = new ReplicaWorld();

        Assert.True(world.Apply(Keyframe(1, [spawn])).Applied);
        Assert.True(world.TryGet(KeyA, out var self));
        Assert.True(GroundAreaOverlay.IsFriendly(self!.FriendlyAreas, areaKey));

        world.Reset();
        var reconnected = new ReplicaSpawn(
            new WireEntityId(21),
            KeyA,
            EntityKind.Player,
            ReplicaSets.Of(Position(3, 4)).With(AreaFriends.Empty.With(areaKey))
        );
        Assert.True(world.Apply(Keyframe(2, [reconnected])).Applied);
        Assert.True(world.TryGet(KeyA, out self));
        Assert.True(GroundAreaOverlay.IsFriendly(self!.FriendlyAreas, areaKey));
        Assert.False(GroundAreaOverlay.IsFriendly(AreaFriends.Empty, areaKey));
    }

    [Fact]
    public void Apply_Update_ChangesOnlyTheReplicatedComponents()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, spawns: [Spawn(7, KeyA)]));

        var result = world.Apply(
            Delta(
                2,
                tick: 101,
                updates: [new ReplicaUpdate(new WireEntityId(7), ReplicaSets.Of(Position(9, 9), null, null, null))]
            )
        );

        Assert.True(result.Applied);
        Assert.Equal(1, result.Updated);
        world.TryGet(KeyA, out var entity);
        Assert.NotNull(entity);
        Assert.Equal(new TilePosition(9, 9), entity.Position.Tile);
        Assert.Equal(new Gameplay.Shared.Vitals.VitalPools(90, 20, 100, 40), entity.Vitals);
        Assert.Equal(2, entity.PositionHistory.Count);
    }

    [Fact]
    public void Apply_Despawn_RemovesBothIndexes()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, spawns: [Spawn(7, KeyA), Spawn(8, KeyB)]));

        var result = world.Apply(Delta(2, despawns: [new ReplicaDespawn(new WireEntityId(7))]));

        Assert.True(result.Applied);
        Assert.Equal(1, result.Despawned);
        Assert.Equal(1, world.Count);
        Assert.False(world.TryGet(new WireEntityId(7), out _));
        Assert.False(world.TryGet(KeyA, out _));
        Assert.True(world.TryGet(new WireEntityId(8), out _));
    }

    [Fact]
    public void Apply_OlderSnapshot_IsSupersededAndMutatesNothing()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(5, spawns: [Spawn(7, KeyA)]));

        var result = world.Apply(Delta(4, spawns: [Spawn(8, KeyB)]));

        Assert.True(result.Superseded);
        Assert.Equal(5u, world.LastSnapshotSequence);
        Assert.Equal(1, world.Count);
        Assert.False(world.TryGet(new WireEntityId(8), out _));
    }

    [Fact]
    public void Apply_SameSequence_Twice_IsSuperseded()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(5, spawns: [Spawn(7, KeyA)]));

        var result = world.Apply(Delta(5, despawns: [new ReplicaDespawn(new WireEntityId(7))]));

        Assert.True(result.Superseded);
        Assert.Equal(1, world.Count);
    }

    [Fact]
    public void Apply_Keyframe_ReplacesTheLiveSetAndResetsTheBaseline()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(3, spawns: [Spawn(7, KeyA), Spawn(8, KeyB)]));

        var result = world.Apply(Keyframe(9, spawns: [Spawn(20, KeyC)]));

        Assert.True(result.Applied);
        Assert.Equal(9u, world.LastSnapshotSequence);
        Assert.Equal(1, world.Count);
        Assert.False(world.TryGet(KeyA, out _));
        Assert.False(world.TryGet(KeyB, out _));
        Assert.True(world.TryGet(new WireEntityId(20), out var entity));
        Assert.Equal(KeyC, entity!.Key);
    }

    [Fact]
    public void Apply_StaleKeyframe_IsSuperseded()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(9, spawns: [Spawn(7, KeyA)]));

        var result = world.Apply(Keyframe(8, spawns: [Spawn(20, KeyC)]));

        Assert.True(result.Superseded);
        Assert.True(world.TryGet(KeyA, out _));
        Assert.False(world.TryGet(KeyC, out _));
    }

    [Fact]
    public void Apply_KeyframeWithUpdates_RequiresKeyframeAndMutatesNothing()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, spawns: [Spawn(7, KeyA)]));

        var result = world.Apply(
            new ReplicaSnapshot(
                10,
                5,
                0,
                0,
                keyframe: true,
                spawns: [],
                updates: [new ReplicaUpdate(new WireEntityId(7), ReplicaSets.Of(Position(1, 1), null, null, null))],
                despawns: []
            )
        );

        Assert.True(result.RequiresKeyframe);
        Assert.Equal(1u, world.LastSnapshotSequence);
        Assert.True(world.TryGet(KeyA, out _));
    }

    [Fact]
    public void Apply_SpawnWithoutPosition_IsDroppedButTheSnapshotApplies()
    {
        var world = new ReplicaWorld();

        var result = world.Apply(
            Delta(
                1,
                spawns:
                [
                    Spawn(7, KeyA),
                    new ReplicaSpawn(new WireEntityId(8), KeyB, EntityKind.GroundItem, ReplicaComponentSet.Empty),
                ]
            )
        );

        Assert.True(result.Applied);
        Assert.Equal(1, result.Spawned);
        Assert.Equal(1, result.DroppedSpawns);
        Assert.Equal(1, world.Count);
        Assert.False(world.TryGet(new WireEntityId(8), out _));
    }

    [Fact]
    public void Apply_UpdateForUnboundAlias_RequiresKeyframeAndDropsTheWholeSnapshot()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, spawns: [Spawn(7, KeyA)]));

        var result = world.Apply(
            Delta(
                2,
                updates:
                [
                    new ReplicaUpdate(new WireEntityId(7), ReplicaSets.Of(Position(5, 5), null, null, null)),
                    new ReplicaUpdate(new WireEntityId(99), ReplicaSets.Of(Position(6, 6), null, null, null)),
                ]
            )
        );

        Assert.True(result.RequiresKeyframe);
        Assert.Equal(1u, world.LastSnapshotSequence);
        world.TryGet(KeyA, out var entity);
        Assert.Equal(new TilePosition(3, 4), entity!.Position.Tile);
    }

    [Fact]
    public void Apply_DespawnForUnboundAlias_IsIgnored()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, spawns: [Spawn(7, KeyA)]));

        var result = world.Apply(Delta(2, despawns: [new ReplicaDespawn(new WireEntityId(42))]));

        Assert.False(result.RequiresKeyframe);
        Assert.Equal(1, world.Count);
    }

    [Fact]
    public void Apply_SpawnRebindingALiveAlias_RequiresKeyframe()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, spawns: [Spawn(7, KeyA)]));

        var result = world.Apply(Delta(2, spawns: [Spawn(7, KeyB)]));

        Assert.True(result.RequiresKeyframe);
        world.TryGet(new WireEntityId(7), out var entity);
        Assert.Equal(KeyA, entity!.Key);
    }

    [Fact]
    public void Apply_SpawnForAKnownKeyUnderANewAlias_ReplacesTheStaleBinding()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, spawns: [Spawn(7, KeyA)]));
        world.Apply(Delta(2, despawns: [new ReplicaDespawn(new WireEntityId(7))]));

        var result = world.Apply(Delta(3, spawns: [Spawn(21, KeyA)]));

        Assert.True(result.Applied);
        Assert.Equal(1, world.Count);
        Assert.False(world.TryGet(new WireEntityId(7), out _));
        Assert.True(world.TryGet(KeyA, out var entity));
        Assert.Equal(new WireEntityId(21), entity!.WireId);
    }

    [Fact]
    public void Apply_AckSequence_NeverMovesBackwards()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, ack: 10, spawns: [Spawn(7, KeyA)]));
        world.Apply(Delta(2, ack: 12));
        world.Apply(Delta(3, ack: 11));

        Assert.Equal(12u, world.LastAckedInputSequence);
    }

    [Fact]
    public void Apply_RecordsPositionHistoryForInterpolation()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, tick: 10, spawns: [Spawn(7, KeyA)]));
        world.Apply(
            Delta(
                2,
                tick: 11,
                updates: [new ReplicaUpdate(new WireEntityId(7), ReplicaSets.Of(Position(4, 4), null, null, null))]
            )
        );
        world.Apply(
            Delta(
                3,
                tick: 12,
                updates: [new ReplicaUpdate(new WireEntityId(7), ReplicaSets.Of(Position(5, 5), null, null, null))]
            )
        );
        world.Apply(
            Delta(
                4,
                tick: 13,
                updates: [new ReplicaUpdate(new WireEntityId(7), ReplicaSets.Of(Position(6, 6), null, null, null))]
            )
        );

        world.TryGet(KeyA, out var entity);
        Assert.NotNull(entity);
        Assert.Equal(3, entity.PositionHistory.Count);
        Assert.Equal(11ul, entity.PositionHistory.Oldest.Tick);
        Assert.Equal(13ul, entity.PositionHistory.Newest.Tick);
    }

    [Fact]
    public void Apply_TwoSnapshotsOnTheSameTick_KeepOneSample()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, tick: 10, spawns: [Spawn(7, KeyA)]));
        world.Apply(
            Delta(
                2,
                tick: 10,
                updates: [new ReplicaUpdate(new WireEntityId(7), ReplicaSets.Of(Position(4, 4), null, null, null))]
            )
        );

        world.TryGet(KeyA, out var entity);
        Assert.NotNull(entity);
        Assert.Equal(1, entity.PositionHistory.Count);
        Assert.Equal(new TilePosition(4, 4), entity.PositionHistory.Newest.Value.Tile);
    }

    [Fact]
    public void Apply_Heartbeat_AdvancesSequenceWithoutRecords()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, spawns: [Spawn(7, KeyA)]));

        var result = world.Apply(Delta(2, ack: 4));

        Assert.True(result.Applied);
        Assert.Equal(2u, world.LastSnapshotSequence);
        Assert.Equal(4u, world.LastAckedInputSequence);
        Assert.Equal(1, world.Count);
    }

    [Fact]
    public void Reset_ClearsEntitiesAndSequences()
    {
        var world = new ReplicaWorld();
        world.Apply(Delta(1, ack: 5, spawns: [Spawn(7, KeyA)]));

        world.Reset();

        Assert.Equal(0, world.Count);
        Assert.Equal(0u, world.LastSnapshotSequence);
        Assert.Equal(0u, world.LastAckedInputSequence);
        Assert.False(world.TryGet(KeyA, out _));
    }

    [Fact]
    public void StatusIds_CachesAndInvalidatesWhenActiveStatusesChange()
    {
        var world = new ReplicaWorld();
        Assert.True(world.Apply(Delta(1, spawns: [Spawn(7, KeyA)])).Applied);
        Assert.True(world.TryGet(KeyA, out var entity));

        Assert.Empty(entity.StatusIds);

        var burn = new ContentId<StatusDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000701"));
        var chill = new ContentId<StatusDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000702"));
        var withBurn = ActiveStatuses.Empty.WithSlot(0, new StatusInstance(burn, EntityKey.Empty, 100, 0, 0, 1));
        Assert.True(
            world
                .Apply(Delta(2, updates: [new ReplicaUpdate(new WireEntityId(7), ReplicaComponentSet.Of(withBurn))]))
                .Applied
        );

        var first = entity.StatusIds;
        Assert.Equal([burn], first);
        Assert.Equal(first, entity.StatusIds);

        var withBoth = withBurn.WithSlot(1, new StatusInstance(chill, EntityKey.Empty, 120, 0, 0, 1));
        Assert.True(
            world
                .Apply(Delta(3, updates: [new ReplicaUpdate(new WireEntityId(7), ReplicaComponentSet.Of(withBoth))]))
                .Applied
        );
        Assert.Equal([burn, chill], entity.StatusIds);

        Assert.True(
            world
                .Apply(
                    Delta(
                        4,
                        updates: [new ReplicaUpdate(new WireEntityId(7), ReplicaComponentSet.Of(ActiveStatuses.Empty))]
                    )
                )
                .Applied
        );
        Assert.Empty(entity.StatusIds);
    }

    private static ReplicaSnapshot Delta(
        uint sequence,
        uint ack = 0,
        ulong tick = 100,
        ReplicaSpawn[]? spawns = null,
        ReplicaUpdate[]? updates = null,
        ReplicaDespawn[]? despawns = null
    )
    {
        return new ReplicaSnapshot(
            tick,
            sequence,
            sequence == 0 ? 0 : sequence - 1,
            ack,
            keyframe: false,
            spawns ?? [],
            updates ?? [],
            despawns ?? []
        );
    }

    private static ReplicaSnapshot Keyframe(uint sequence, ReplicaSpawn[]? spawns = null)
    {
        return new ReplicaSnapshot(100, sequence, 0, 0, keyframe: true, spawns ?? [], [], []);
    }

    private static ReplicaSpawn Spawn(uint alias, EntityKey key)
    {
        return new ReplicaSpawn(
            new WireEntityId(alias),
            key,
            EntityKind.Player,
            ReplicaSets
                .Of(Position(3, 4), new AppearanceView(AssetId.Empty, 1, 1, 2, 3), null)
                .With(new Gameplay.Shared.Vitals.VitalPools(90, 20, 100, 40))
        );
    }

    private static PositionView Position(int tileX, int tileY)
    {
        return new PositionView(
            new TilePosition(tileX, tileY),
            new WorldPosition((tileX * WorldUnits.PerTile) + 512, (tileY * WorldUnits.PerTile) + 512),
            Direction.Down
        );
    }
}
