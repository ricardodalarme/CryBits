using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Client.Replication;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using CryBits.Networking.Snapshots;

namespace CryBits.Client.Tests.Replication;

/// <summary>Projects real wire snapshots onto presentation views.</summary>
public sealed class ReplicaSnapshotMapperTests
{
    [Fact]
    public void Map_SpawnCarriesEveryKnownComponent()
    {
        EntityKey key = SnapshotFactory.NewKey(0x11);
        byte[] payload = SnapshotFactory.Encode(1, spawns: [SnapshotFactory.PlayerSpawn(7, key, 2, 3)]);

        SnapshotReadResult read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        ReplicaSnapshot mapped = new ReplicaSnapshotMapper().Map(read);

        ReplicaSpawn spawn = Assert.Single(mapped.Spawns);
        Assert.Equal(new WireEntityId(7), spawn.Id);
        Assert.Equal(key, spawn.Key);
        Assert.Equal(EntityKind.Player, spawn.Kind);
        Assert.Equal(new TilePosition(2, 3), spawn.Components.Find<Position>()!.Value.Tile);
        Assert.Equal(new CryBits.Gameplay.Shared.Vitals.VitalPools(100, 50, 100, 50), spawn.Components.Find<CryBits.Gameplay.Shared.Vitals.VitalPools>());
        Assert.Equal(3, spawn.Components.Find<Appearance>()!.Value.Body);
        Assert.False(spawn.Components.Has<InventoryState>());
        Assert.False(mapped.Keyframe);
    }

    [Fact]
    public void Map_Staff_profile_carries_mark_colour_and_flags()
    {
        EntityKey key = SnapshotFactory.NewKey(0x66);
        Guid classId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        byte[] payload = SnapshotFactory.Encode(
            1,
            spawns:
            [
                SnapshotFactory.Spawn(
                    4,
                    key,
                    EntityKind.Player,
                    SnapshotFactory.Set(
                        (SnapshotComponentId.Position, SnapshotFactory.Position(1, 1, 1024, 1024, Direction.Down)),
                        (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
                        (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)),
                        (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<PlayerProfile>(), SnapshotFactory.Profile(classId, "Hero", "[GM]", 0xFF102030, 3)))),
            ]);

        SnapshotReadResult read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());
        ReplicaSnapshot mapped = new ReplicaSnapshotMapper().Map(read);
        var world = new ReplicaWorld();
        Assert.True(world.Apply(mapped).Applied);

        Assert.True(world.TryGet(key, out ReplicaEntity? entity));
        ProfileView profile = Assert.IsType<ProfileView>(entity!.Profile);
        Assert.Equal("[GM] Hero", profile.DisplayName);
        Assert.Equal(0xFF102030u, profile.Color);
        Assert.Equal((byte)3, profile.StaffFlags);
    }

    [Fact]
    public void Map_DropsUnknownComponentBodies()
    {
        byte[] payload = SnapshotFactory.Encode(
            1,
            spawns:
            [
                SnapshotFactory.Spawn(
                    4,
                    SnapshotFactory.NewKey(0x22),
                    CryBits.Contracts.Common.EntityKind.GroundItem,
                    SnapshotFactory.Set(
                        (SnapshotComponentId.Position, SnapshotFactory.Position(1, 1, 1024, 1024, Direction.Up)),
                        (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(Guid.Empty, 1, 0, 0, 0)),
                        (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.GroundItems.GroundItem>(), [0x00]),
                        (99, [0xDE, 0xAD, 0xBE, 0xEF]))),
            ]);

        SnapshotReadResult read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        ReplicaSnapshot mapped = new ReplicaSnapshotMapper().Map(read);

        ReplicaSpawn spawn = Assert.Single(mapped.Spawns);
        Assert.True(spawn.Components.Has<Position>());
        Assert.True(spawn.Components.Has<Appearance>());

        var world = new ReplicaWorld();
        ReplicaApplyResult applied = world.Apply(mapped);
        Assert.True(applied.Applied);
        Assert.Equal(1, world.Count);
    }

    [Fact]
    public void Map_DropsAMalformedKnownBodyWithoutFailingTheSnapshot()
    {
        byte[] payload = SnapshotFactory.Encode(
            1,
            spawns:
            [
                SnapshotFactory.Spawn(
                    4,
                    SnapshotFactory.NewKey(0x33),
                    CryBits.Contracts.Common.EntityKind.GroundItem,
                    SnapshotFactory.Set(
                        (SnapshotComponentId.Position, SnapshotFactory.Position(1, 1, 1024, 1024, Direction.Up)),
                        (SnapshotComponentId.Appearance, [0x00, 0x01, 0x02]),
                        (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.GroundItems.GroundItem>(), [0x00]))),
            ]);

        SnapshotReadResult read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        ReplicaSnapshot mapped = new ReplicaSnapshotMapper().Map(read);

        ReplicaSpawn spawn = Assert.Single(mapped.Spawns);
        Assert.True(spawn.Components.Has<Position>());
        Assert.False(spawn.Components.Has<Appearance>());
    }

    [Fact]
    public void Map_UpdateProjectsOnlyTheChangedComponents()
    {
        byte[] payload = SnapshotFactory.Encode(
            2,
            baselineSequence: 1,
            spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x44), 1, 1)],
            updates: [SnapshotFactory.Update(8, ReplicaComponentMask.Vitals(10, 5, 20, 10))]);

        SnapshotReadResult read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        ReplicaSnapshot mapped = new ReplicaSnapshotMapper().Map(read);

        ReplicaUpdate update = Assert.Single(mapped.Updates);
        Assert.Equal(typeof(CryBits.Gameplay.Shared.Vitals.VitalPools), Assert.Single(update.Components.Components).Type);
        Assert.False(update.Components.Has<Position>());
    }

    [Fact]
    public void Map_Inventory_ProjectsSlots()
    {
        Guid item = Guid.Parse("44444444-4444-4444-4444-444444444444");
        List<(Guid? Item, int Amount)> slots = [(null, 0), (item, 7)];
        byte[] inventoryBody = SnapshotFactory.Inventory(slots);
        byte[] payload = SnapshotFactory.Encode(
            1,
            spawns:
            [
                SnapshotFactory.Spawn(
                    4,
                    SnapshotFactory.NewKey(0x55),
                    CryBits.Contracts.Common.EntityKind.GroundItem,
                    SnapshotFactory.Set(
                        (SnapshotComponentId.Position, SnapshotFactory.Position(1, 1, 1024, 1024, Direction.Up)),
                        (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(Guid.Empty, 0, 0, 0, 0)),
                        (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.GroundItems.GroundItem>(), [0x00]),
                        (SnapshotComponentId.Inventory, inventoryBody))),
            ]);

        SnapshotReadResult read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        ReplicaSnapshot mapped = new ReplicaSnapshotMapper().Map(read);

        var world = new ReplicaWorld();
        Assert.True(world.Apply(mapped).Applied);
        InventoryView inventory = Assert.IsType<InventoryView>(Assert.Single(world.Entities).Inventory);
        Assert.Equal(CryBits.Gameplay.Shared.Inventory.InventoryState.Capacity, inventory.Slots.Length);
        Assert.Equal(1, inventory.UsedSlotCount);
        Assert.Equal(7, inventory[1].Amount);
        Assert.Equal(item, inventory[1].Item.Value);
    }

    [Fact]
    public void Map_RejectsAFailedDecode()
    {
        var mapper = new ReplicaSnapshotMapper();

        Assert.Throws<ArgumentException>(() => mapper.Map(default));
    }
}
