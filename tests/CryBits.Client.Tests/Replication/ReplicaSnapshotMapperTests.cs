using CryBits.Client.Replication;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>Projects real wire snapshots onto presentation views.</summary>
public sealed class ReplicaSnapshotMapperTests
{
    [Fact]
    public void Map_SpawnCarriesEveryKnownComponent()
    {
        var key = SnapshotFactory.NewKey(0x11);
        var payload = SnapshotFactory.Encode(1, spawns: [SnapshotFactory.PlayerSpawn(7, key, 2, 3)]);

        var read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        var mapped = new ReplicaSnapshotMapper().Map(read);

        var spawn = Assert.Single(mapped.Spawns);
        Assert.Equal(new WireEntityId(7), spawn.Id);
        Assert.Equal(key, spawn.Key);
        Assert.Equal(EntityKind.Player, spawn.Kind);
        Assert.Equal(new TilePosition(2, 3), spawn.Components.Find<Position>()!.Value.Tile);
        Assert.Equal(
            new Gameplay.Shared.Vitals.VitalPools(100, 50, 100, 50),
            spawn.Components.Find<Gameplay.Shared.Vitals.VitalPools>()
        );
        Assert.Equal(3, spawn.Components.Find<Appearance>()!.Value.Body);
        Assert.False(spawn.Components.Has<InventoryState>());
        Assert.False(mapped.Keyframe);
    }

    [Fact]
    public void Map_Staff_profile_carries_mark_colour_and_flags()
    {
        var key = SnapshotFactory.NewKey(0x66);
        var classId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var payload = SnapshotFactory.Encode(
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
                        (
                            SnapshotComponentId.Appearance,
                            SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
                        ),
                        (
                            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<PlayerProfile>(),
                            SnapshotFactory.Profile(classId, "Hero", "[GM]", 0xFF102030, 3)
                        )
                    )
                ),
            ]
        );

        var read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());
        var mapped = new ReplicaSnapshotMapper().Map(read);
        var world = new ReplicaWorld();
        Assert.True(world.Apply(mapped).Applied);

        Assert.True(world.TryGet(key, out var entity));
        var profile = Assert.IsType<ProfileView>(entity!.Profile);
        Assert.Equal("[GM] Hero", profile.DisplayName);
        Assert.Equal(0xFF102030u, profile.Color);
        Assert.Equal((byte)3, profile.StaffFlags);
    }

    [Fact]
    public void Map_DropsUnknownComponentBodies()
    {
        var payload = SnapshotFactory.Encode(
            1,
            spawns:
            [
                SnapshotFactory.Spawn(
                    4,
                    SnapshotFactory.NewKey(0x22),
                    EntityKind.GroundItem,
                    SnapshotFactory.Set(
                        (SnapshotComponentId.Position, SnapshotFactory.Position(1, 1, 1024, 1024, Direction.Up)),
                        (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(Guid.Empty, 1, 0, 0, 0)),
                        (
                            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.GroundItems.GroundItem>(),
                            [0x00]
                        ),
                        (99, [0xDE, 0xAD, 0xBE, 0xEF])
                    )
                ),
            ]
        );

        var read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        var mapped = new ReplicaSnapshotMapper().Map(read);

        var spawn = Assert.Single(mapped.Spawns);
        Assert.True(spawn.Components.Has<Position>());
        Assert.True(spawn.Components.Has<Appearance>());

        var world = new ReplicaWorld();
        var applied = world.Apply(mapped);
        Assert.True(applied.Applied);
        Assert.Equal(1, world.Count);
    }

    [Fact]
    public void Map_DropsAMalformedKnownBodyWithoutFailingTheSnapshot()
    {
        var payload = SnapshotFactory.Encode(
            1,
            spawns:
            [
                SnapshotFactory.Spawn(
                    4,
                    SnapshotFactory.NewKey(0x33),
                    EntityKind.GroundItem,
                    SnapshotFactory.Set(
                        (SnapshotComponentId.Position, SnapshotFactory.Position(1, 1, 1024, 1024, Direction.Up)),
                        (SnapshotComponentId.Appearance, [0x00, 0x01, 0x02]),
                        (
                            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.GroundItems.GroundItem>(),
                            [0x00]
                        )
                    )
                ),
            ]
        );

        var read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        var mapped = new ReplicaSnapshotMapper().Map(read);

        var spawn = Assert.Single(mapped.Spawns);
        Assert.True(spawn.Components.Has<Position>());
        Assert.False(spawn.Components.Has<Appearance>());
    }

    [Fact]
    public void Map_UpdateProjectsOnlyTheChangedComponents()
    {
        var payload = SnapshotFactory.Encode(
            2,
            baselineSequence: 1,
            spawns: [SnapshotFactory.PlayerSpawn(7, SnapshotFactory.NewKey(0x44), 1, 1)],
            updates: [SnapshotFactory.Update(8, ReplicaComponentMask.Vitals(10, 5, 20, 10))]
        );

        var read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        var mapped = new ReplicaSnapshotMapper().Map(read);

        var update = Assert.Single(mapped.Updates);
        Assert.Equal(typeof(Gameplay.Shared.Vitals.VitalPools), Assert.Single(update.Components.Components).Type);
        Assert.False(update.Components.Has<Position>());
    }

    [Fact]
    public void Map_Inventory_ProjectsSlots()
    {
        var item = Guid.Parse("44444444-4444-4444-4444-444444444444");
        List<(Guid? Item, int Amount)> slots = [(null, 0), (item, 7)];
        var inventoryBody = SnapshotFactory.Inventory(slots);
        var payload = SnapshotFactory.Encode(
            1,
            spawns:
            [
                SnapshotFactory.Spawn(
                    4,
                    SnapshotFactory.NewKey(0x55),
                    EntityKind.GroundItem,
                    SnapshotFactory.Set(
                        (SnapshotComponentId.Position, SnapshotFactory.Position(1, 1, 1024, 1024, Direction.Up)),
                        (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(Guid.Empty, 0, 0, 0, 0)),
                        (
                            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.GroundItems.GroundItem>(),
                            [0x00]
                        ),
                        (SnapshotComponentId.Inventory, inventoryBody)
                    )
                ),
            ]
        );

        var read = SnapshotFactory.Decode(payload);
        Assert.True(read.Success, read.Error?.ToString());

        var mapped = new ReplicaSnapshotMapper().Map(read);

        var world = new ReplicaWorld();
        Assert.True(world.Apply(mapped).Applied);
        var inventory = Assert.IsType<InventoryView>(Assert.Single(world.Entities).Inventory);
        Assert.Equal(InventoryState.Capacity, inventory.Slots.Length);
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
