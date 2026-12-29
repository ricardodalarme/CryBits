using CryBits.Client.Replication;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Spells;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Server.Replication.Snapshots;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// What one client holds after a server snapshot: its own character, another player, an NPC and a ground item.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class WhatClientsSeeTests
{
    private static readonly ContentId<ItemDefinition> Sword = new(Guid.Parse("12121212-1212-1212-1212-121212121212"));

    [Fact]
    public void A_client_sees_its_own_character_whole()
    {
        var seen = new Seen();

        Assert.Equal(new TilePosition(10, 10), seen.Self.Position.Tile);
        Assert.Equal(Direction.Down, seen.Self.Position.Facing);
        Assert.NotNull(seen.Self.Movement);
        Assert.Equal(2, seen.Self.Appearance.Palette);
        Assert.Equal(3, seen.Self.Inventory!.Slots[0].Amount);
        Assert.Equal(InventoryState.Capacity, seen.Self.Inventory.Slots.Length);
        Assert.Equal(120, seen.Self.Progression!.Value.Experience);
        Assert.Equal(EquipmentState.Capacity, seen.Self.Equipment!.Slots.Length);
    }

    [Fact]
    public void A_client_never_sees_another_players_bag_or_attributes()
    {
        var seen = new Seen();

        Assert.Null(seen.Other.Inventory);
        Assert.Null(seen.Other.Progression);
        Assert.Null(seen.Other.Hotbar);
        Assert.Equal(2, seen.Other.Appearance.Palette);
        Assert.NotNull(seen.Other.Movement);

        seen.Change(zone =>
        {
            ReplicationTestKit.SetInventorySlot(zone, seen.OtherHandle, 3, 2);
            using var progression = zone.World.Write<ProgressionState>(seen.OtherHandle);
            progression.Value = progression.Value with { Experience = 9999 };
        });

        Assert.Null(seen.Other.Inventory);
        Assert.Null(seen.Other.Progression);
    }

    [Fact]
    public void A_client_sees_another_players_level_as_it_changes()
    {
        var seen = new Seen();

        Assert.Equal(3, seen.Other.Get<ShownLevel>().Level);

        seen.Change(zone =>
        {
            using var progression = zone.World.Write<ProgressionState>(seen.OtherHandle);
            progression.Value = progression.Value with { Level = 4 };
        });

        Assert.Equal(4, seen.Other.Get<ShownLevel>().Level);
        Assert.Null(seen.Other.Progression);
    }

    [Fact]
    public void A_client_sees_only_the_worn_items_that_change_another_players_look()
    {
        var seen = new Seen();
        seen.Change(zone =>
        {
            foreach (var handle in new[] { seen.SelfHandle, seen.OtherHandle })
            {
                using var equipment = zone.World.Write<EquipmentState>(handle);
                equipment.Value = EquipmentState
                    .Empty.With(EquipmentSlot.Weapon, new ItemStack(Sword, 1))
                    .With(EquipmentSlot.Accessory, new ItemStack(ReplicationTestKit.ItemId, 1));
            }
        });

        Assert.Equal(Sword, seen.Other.Equipment!.Slots[(int)EquipmentSlot.Weapon].Item);
        Assert.True(seen.Other.Equipment.Slots[(int)EquipmentSlot.Accessory].IsEmpty);
        Assert.Equal(ReplicationTestKit.ItemId, seen.Self.Equipment!.Slots[(int)EquipmentSlot.Accessory].Item);
    }

    [Fact]
    public void A_client_sees_an_npc_and_a_ground_item_drawn_from_content()
    {
        var seen = new Seen();

        Assert.Equal(ReplicationTestKit.NpcSprite, seen.Npc.Appearance.Sprite);
        Assert.Equal(ReplicationTestKit.NpcId, seen.Npc.Npc);
        Assert.Equal(ReplicationTestKit.ItemIcon, seen.Ground.Appearance.Sprite);
        Assert.Equal(new GroundItem(ReplicationTestKit.ItemId, 2, 0), seen.Ground.GroundItem);
        Assert.Null(seen.Npc.Inventory);
    }

    [Fact]
    public void A_client_never_learns_an_npcs_target_or_an_items_owner()
    {
        var seen = new Seen();
        seen.Change(zone =>
        {
            using (var npc = zone.World.Write<NpcState>(seen.NpcHandle))
            {
                npc.Value = npc.Value with { Target = seen.SelfHandle, SpawnIndex = 7, RespawnTick = 1234 };
            }

            using var ground = zone.World.Write<GroundItem>(seen.GroundHandle);
            ground.Value = ground.Value with { DespawnTick = 900, Owner = EntityKey.New(), OwnedUntilTick = 500 };
        });

        Assert.Equal(new NpcState(ReplicationTestKit.NpcId, EntityHandle.None, -1, 0), seen.Npc.Get<NpcState>());
        Assert.Equal(new GroundItem(ReplicationTestKit.ItemId, 2, 0), seen.Ground.GroundItem);
    }

    [Fact]
    public void A_client_never_learns_whom_a_caster_aims_at()
    {
        var seen = new Seen();
        seen.Change(zone =>
        {
            using var casting = zone.World.Write<Casting>(seen.OtherHandle);
            casting.Value = casting
                .Value.Begin(new ContentId<SpellDefinition>(Sword.Value), seen.SelfHandle, 1, 30, 5, 6)
                .WithProjectile(
                    0,
                    new Projectile(Sword.Value, seen.SelfHandle, 1, 2, 3, 4, 100, 1, 0, seen.NpcHandle, default)
                );
        });

        var shown = seen.Other.Get<Casting>();
        Assert.True(shown.IsCasting);
        Assert.Equal(default, shown.Target);
        Assert.Equal(default, shown.Projectiles[0].Target);
        Assert.Equal(default, shown.Projectiles[0].LastHit);
        Assert.Equal(3, shown.Projectiles[0].VelocityX);
    }

    [Fact]
    public void A_client_sees_a_bag_change_slot_by_slot()
    {
        var seen = new Seen();

        seen.Change(zone => ReplicationTestKit.SetInventorySlot(zone, seen.SelfHandle, 5, 4));
        Assert.Equal(4, seen.Self.Inventory!.Slots[5].Amount);
        Assert.Equal(3, seen.Self.Inventory.Slots[0].Amount);

        seen.Change(zone =>
        {
            using var bag = zone.World.Write<InventoryState>(seen.SelfHandle);
            bag.Value = bag.Value.ClearSlot(0);
        });
        Assert.True(seen.Self.Inventory!.Slots[0].IsEmpty);
        Assert.Equal(4, seen.Self.Inventory.Slots[5].Amount);
    }

    // The sizes are the ones measured before components travelled by one route. A packet may only get smaller.
    [Fact]
    public void No_entry_is_larger_than_it_was()
    {
        var seen = new Seen();
        var sizes = new SortedDictionary<string, int>
        {
            ["self spawn"] = seen.SpawnBytes(seen.SelfHandle),
            ["other spawn"] = seen.SpawnBytes(seen.OtherHandle),
            ["npc spawn"] = seen.SpawnBytes(seen.NpcHandle),
            ["ground item spawn"] = seen.SpawnBytes(seen.GroundHandle),
            ["move"] = seen.UpdateBytes(seen.SelfHandle, zone =>
                ReplicationTestKit.Move(zone, seen.SelfHandle, 11, 10)
            ),
            ["one bag slot"] = seen.UpdateBytes(seen.SelfHandle, zone =>
                ReplicationTestKit.SetInventorySlot(zone, seen.SelfHandle, 9, 1)
            ),
            ["full bag"] = seen.UpdateBytes(seen.SelfHandle, zone =>
            {
                for (var slot = 0; slot < InventoryState.Capacity; slot++)
                {
                    ReplicationTestKit.SetInventorySlot(zone, seen.SelfHandle, slot, 2);
                }
            }),
            ["progression"] = seen.UpdateBytes(seen.SelfHandle, zone =>
            {
                using var value = zone.World.Write<ProgressionState>(seen.SelfHandle);
                value.Value = value.Value with { Experience = 121 };
            }),
            ["casting at a target"] = seen.UpdateBytes(seen.OtherHandle, zone =>
            {
                using var casting = zone.World.Write<Casting>(seen.OtherHandle);
                casting.Value = casting.Value.Begin(
                    new ContentId<SpellDefinition>(Sword.Value),
                    seen.SelfHandle,
                    1,
                    30,
                    5,
                    6
                );
            }),
            ["walking"] = seen.UpdateBytes(seen.SelfHandle, zone =>
            {
                ReplicationTestKit.Move(zone, seen.SelfHandle, 12, 11);
                using var movement = zone.World.Write<MovementState>(seen.SelfHandle);
                movement.Value = movement.Value with { Heading = 3, Moving = true };
            }),
        };

        TestContext.Current.TestOutputHelper!.WriteLine(
            string.Join("; ", sizes.Select(size => $"{size.Key}={size.Value}"))
        );
        foreach (var (name, limit) in Limits)
        {
            Assert.True(sizes[name] > 0, $"{name} was not sent.");
            Assert.True(sizes[name] <= limit, $"{name} is {sizes[name]} bytes, was at most {limit}.");
        }
    }

    private static readonly Dictionary<string, int> Limits = new()
    {
        ["self spawn"] = 220,
        ["other spawn"] = 162,
        ["npc spawn"] = 108,
        ["ground item spawn"] = 77,
        ["move"] = 13,
        ["one bag slot"] = 27,
        ["full bag"] = 1286,
        ["progression"] = 37,
        ["casting at a target"] = 337,
        ["walking"] = 20,
    };

    private sealed class Seen
    {
        private readonly ReplicationHarness _harness;
        private readonly ReplicaSnapshotMapper _mapper = new();
        private readonly ReplicaWorld _replica = new();

        public Seen()
        {
            _harness = new ReplicationHarness(content: Content());
            OtherHandle = ReplicationTestKit.NewPlayer(_harness.Zone, 11, 10, "Other");
            _ = _harness.Zone.World.Add(OtherHandle, Casting.Empty);
            NpcHandle = ReplicationTestKit.NewNpc(_harness.Zone, 12, 10);
            GroundHandle = ReplicationTestKit.NewGroundItem(_harness.Zone, 13, 10);
            First = Apply(_harness.Tick());
        }

        public EntityHandle SelfHandle => _harness.LocalPlayer;

        public EntityHandle OtherHandle { get; }

        public EntityHandle NpcHandle { get; }

        public EntityHandle GroundHandle { get; }

        public ReplicaEntity Self => Of(SelfHandle);

        public ReplicaEntity Other => Of(OtherHandle);

        public ReplicaEntity Npc => Of(NpcHandle);

        public ReplicaEntity Ground => Of(GroundHandle);

        private SnapshotBytes First { get; }

        public SnapshotBytes Change(Action<ZoneState> mutate) => Apply(_harness.Tick(mutate));

        public int SpawnBytes(EntityHandle handle) => First.Spawns[_harness.AliasOf(handle).Value];

        public int UpdateBytes(EntityHandle handle, Action<ZoneState> mutate) =>
            Change(mutate).Updates.GetValueOrDefault(_harness.AliasOf(handle).Value, -1);

        private ReplicaEntity Of(EntityHandle handle) =>
            _replica.Entities.Single(entity => entity.Key == _harness.Zone.World.Entities.Key(handle));

        private SnapshotBytes Apply(SnapshotBuildResult built)
        {
            var decoded = ReplicationHarness.Decode(built);
            _replica.Apply(_mapper.Map(in decoded));
            _harness.Ack(built.SnapshotSequence);
            return new SnapshotBytes(
                decoded.Spawns.ToDictionary(spawn => spawn.Id.Value, spawn => spawn.Components.Length),
                decoded.Updates.ToDictionary(update => update.Id.Value, update => update.Components.Length)
            );
        }

        private static ContentSnapshot Content()
        {
            var basic = ReplicationTestKit.NewContent();
            var plain = basic.Definitions.Items.Get(ReplicationTestKit.ItemId);
            var shown = plain with { Id = Sword, Appearance = new ItemAppearance() };
            return new ContentSnapshot(
                basic.Revision,
                basic.SchemaVersion,
                new DefinitionSet(
                    basic.Definitions.Classes,
                    new DefinitionCatalog<ItemDefinition>([plain, shown]),
                    basic.Definitions.Npcs,
                    basic.Definitions.Shops,
                    basic.Definitions.Tilesets
                ),
                basic.Maps,
                basic.Assets,
                basic.Rules,
                basic.Localization
            );
        }

        internal sealed record SnapshotBytes(Dictionary<uint, int> Spawns, Dictionary<uint, int> Updates);
    }
}
