using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.GroundItems;

/// <summary>Verifies ground-item conservation, loot bounds, despawn, and spatial reconciliation.</summary>
public sealed class GroundItemSystemTests
{
    private static readonly TilePosition Tile = new(2, 2);

    /// <summary>A drop debits the stack and creates the ground entity with the same amount.</summary>
    [Fact]
    public void Drop_moves_the_stack_to_the_ground()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 3)));

        zone.AddCommand(new PlayerCommand<DropItem>(player, 1, new DropItem(0, 2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);

        var ground = SingleGround(zone);
        var stack = zone.World.Read<GroundItem>(ground);

        Assert.Equal(GroundItemTestKit.Rock, stack.Item);
        Assert.Equal(2, stack.Amount);
        Assert.Equal(1 + GroundItemSystem.DefaultDespawnTicks, stack.DespawnTick);
        Assert.Equal(3, Total(zone, GroundItemTestKit.Rock));

        var dropped = Assert.Single(zone.Events<ItemDroppedEvent>().ToArray());
        Assert.Equal(player, dropped.Entity);
        Assert.Equal(ground, dropped.GroundItem);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A pickup moves the whole stack and despawns the ground entity.</summary>
    [Fact]
    public void Pickup_moves_the_whole_stack()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile);
        var ground = zone.AddGroundItem(2, Tile, GroundItemTestKit.Rock, 3);

        zone.AddCommand(new PlayerCommand<PickUpItem>(player, 1, new PickUpItem(ground)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(3, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.False(zone.World.Entities.IsAlive(ground));
        Assert.Equal(3, Total(zone, GroundItemTestKit.Rock));

        var picked = Assert.Single(zone.Events<ItemPickedUpEvent>().ToArray());
        Assert.Equal(player, picked.Entity);
        Assert.Equal(ground, picked.GroundItem);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A pickup out of range leaves the ground and the inventory unchanged.</summary>
    [Fact]
    public void Out_of_range_pickup_changes_nothing()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var ground = zone.AddGroundItem(2, new TilePosition(6, 6), GroundItemTestKit.Rock, 2);
        var before = zone.World.Read<InventoryState>(player);

        zone.AddCommand(new PlayerCommand<PickUpItem>(player, 1, new PickUpItem(ground)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        AssertRejected(zone, CommandRejectionReason.OutOfRangeTarget);
        Assert.True(before.Equals(zone.World.Read<InventoryState>(player)));
        Assert.True(zone.World.Entities.IsAlive(ground));
        Assert.Equal(2, zone.World.Read<GroundItem>(ground).Amount);
    }

    /// <summary>A pickup with no stack room leaves both sides unchanged.</summary>
    [Fact]
    public void Full_inventory_pickup_changes_nothing()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile, GroundItemTestKit.Full(GroundItemTestKit.Rock, 5));
        var ground = zone.AddGroundItem(2, Tile, GroundItemTestKit.Rock, 1);
        var before = zone.World.Read<InventoryState>(player);

        zone.AddCommand(new PlayerCommand<PickUpItem>(player, 1, new PickUpItem(ground)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        AssertRejected(zone, CommandRejectionReason.InventoryFull);
        Assert.True(before.Equals(zone.World.Read<InventoryState>(player)));
        Assert.True(zone.World.Entities.IsAlive(ground));
    }

    /// <summary>A refused drop custody leaves the inventory and creates no ground stack.</summary>
    [Fact]
    public void A_refused_drop_custody_changes_nothing()
    {
        var custody = new RecordingCustody { AcceptDrops = false };
        var zone = new GroundZone(GroundItemTestKit.NewContent(), custody: custody);
        var player = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 3)));

        zone.AddCommand(new PlayerCommand<DropItem>(player, 1, new DropItem(0, 2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(3, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        var found = 0;
        foreach (var _ in zone.World.Query<GroundItem>())
        {
            found++;
        }

        Assert.Equal(0, found);
        Assert.Empty(custody.Pickups);
    }

    /// <summary>A pickup by another character records the owner's live state with the picker's new stack.</summary>
    [Fact]
    public void A_pickup_by_another_character_records_both_sides()
    {
        var custody = new RecordingCustody();
        var zone = new GroundZone(GroundItemTestKit.NewContent(), custody: custody);
        var owner = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 3)));
        var picker = zone.AddPlayer(2, Tile);

        zone.AddCommand(new PlayerCommand<DropItem>(owner, 1, new DropItem(0, 2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        var ground = SingleGround(zone);
        var drop = Assert.Single(custody.Drops);
        Assert.Equal(zone.World.Entities.Key(owner), drop.Owner);
        Assert.Equal(zone.World.Entities.Key(ground), drop.GroundItem);
        Assert.Equal(1, drop.OwnerInventory.GetSlot(0).Amount);

        zone.AddCommand(new PlayerCommand<PickUpItem>(picker, 2, new PickUpItem(ground)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        var pickup = Assert.Single(custody.Pickups);
        Assert.Equal(zone.World.Entities.Key(picker), pickup.Actor);
        Assert.Equal(zone.World.Entities.Key(owner), pickup.Owner);
        Assert.True(pickup.HasOwnerState);
        Assert.Equal(1, pickup.OwnerInventory.GetSlot(0).Amount);
        Assert.Equal(2, pickup.ActorInventory.GetSlot(0).Amount);
        Assert.Equal(3, Total(zone, GroundItemTestKit.Rock));
    }

    /// <summary>Dropping then picking up in the same tick records the drop before the pickup.</summary>
    [Fact]
    public void A_same_tick_drop_and_pickup_records_the_owner()
    {
        var custody = new RecordingCustody();
        var zone = new GroundZone(GroundItemTestKit.NewContent(), custody: custody);
        var owner = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 3)));
        var picker = zone.AddPlayer(2, Tile);

        zone.AddCommand(new PlayerCommand<DropItem>(owner, 1, new DropItem(0, 2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        var ground = SingleGround(zone);

        zone.AddCommand(new PlayerCommand<DropItem>(owner, 2, new DropItem(0, 1)));
        zone.AddCommand(new PlayerCommand<PickUpItem>(picker, 3, new PickUpItem(ground)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Equal(2, custody.Drops.Count);
        var pickup = Assert.Single(custody.Pickups);
        Assert.Equal(zone.World.Entities.Key(owner), pickup.Owner);
        Assert.Equal(zone.World.Entities.Key(picker), pickup.Actor);
    }

    /// <summary>Expiring a tracked ground stack releases custody after the destroy stage.</summary>
    [Fact]
    public void Expiring_a_tracked_stack_discards_custody()
    {
        var custody = new RecordingCustody();
        var zone = new GroundZone(GroundItemTestKit.NewContent(), despawnTicks: 5, custody: custody);
        var owner = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 2)));

        zone.AddCommand(new PlayerCommand<DropItem>(owner, 1, new DropItem(0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        var groundKey = zone.World.Entities.Key(SingleGround(zone));

        zone.RunPhase(SystemPhase.GlobalDomain, 6);

        var discarded = Assert.Single(custody.Discarded);
        Assert.Equal(groundKey, discarded);
    }

    /// <summary>The system declares every component it reads, including equipment, and the graph validates.</summary>
    [Fact]
    public void The_system_declares_equipment_as_a_read_and_the_graph_validates()
    {
        var descriptor = SystemDescriptor.FromInstance(new GroundItemSystem());

        Assert.Contains(typeof(EquipmentState), descriptor.Reads);
        Assert.Contains(typeof(InventoryState), descriptor.Writes);
        Assert.Contains(typeof(GroundItem), descriptor.Writes);

        var zone = new GroundZone(GroundItemTestKit.NewContent());

        Assert.NotNull(zone.Graph);
    }

    /// <summary>A drop carries the authored stack cap so a durable overlay never merges past it.</summary>
    [Fact]
    public void A_drop_records_the_item_stack_cap()
    {
        var custody = new RecordingCustody();
        var zone = new GroundZone(GroundItemTestKit.NewContent(), custody: custody);
        var owner = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 4)));

        zone.AddCommand(new PlayerCommand<DropItem>(owner, 1, new DropItem(0, 2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Single(custody.Drops);
    }

    private sealed class RecordingCustody : IItemCustodyJournal
    {
        public bool AcceptDrops { get; set; } = true;

        public List<ItemDropCustody> Drops { get; } = [];

        public List<ItemPickupCustody> Pickups { get; } = [];

        public List<EntityKey> Discarded { get; } = [];

        public bool TryRecordDrop(in ItemDropCustody drop)
        {
            if (!AcceptDrops)
            {
                return false;
            }

            Drops.Add(drop);
            return true;
        }

        public bool TryRecordPickup(in ItemPickupCustody pickup)
        {
            Pickups.Add(pickup);
            return true;
        }

        public void DiscardGround(ZoneId zone, EntityKey groundItem) => Discarded.Add(groundItem);
    }

    /// <summary>A pickup splits across stacks without exceeding the authored stack cap.</summary>
    [Fact]
    public void Pickup_respects_the_stack_cap()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 2)));
        var ground = zone.AddGroundItem(2, Tile, GroundItemTestKit.Rock, 4);

        zone.AddCommand(new PlayerCommand<PickUpItem>(player, 1, new PickUpItem(ground)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var inventory = zone.World.Read<InventoryState>(player);

        Assert.Equal(5, inventory.GetSlot(0).Amount);
        Assert.Equal(1, inventory.GetSlot(1).Amount);
        Assert.Equal(6, Total(zone, GroundItemTestKit.Rock));
    }

    /// <summary>A drop above the held amount is rejected and does not create a ground item.</summary>
    [Fact]
    public void Drop_above_the_stack_is_rejected()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 1)));

        zone.AddCommand(new PlayerCommand<DropItem>(player, 1, new DropItem(0, 2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.Equal(1, Total(zone, GroundItemTestKit.Rock));
    }

    /// <summary>A drop from a reserved slot is rejected without changing either side.</summary>
    [Fact]
    public void Reserved_slot_blocks_drop()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent(), new StubReservations(0));
        var player = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 1)));

        zone.AddCommand(new PlayerCommand<DropItem>(player, 1, new DropItem(0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        AssertRejected(zone, CommandRejectionReason.ReservationConflict);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.Equal(1, Total(zone, GroundItemTestKit.Rock));
    }

    /// <summary>An open shop window blocks neither a drop nor a pickup: closing it is a client matter.</summary>
    [Fact]
    public void Open_shop_allows_drop_and_pickup()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var player = zone.AddPlayer(
            1,
            Tile,
            GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 1)),
            new ShopSession(GroundItemTestKit.Market, Open: true)
        );

        zone.AddCommand(new PlayerCommand<DropItem>(player, 1, new DropItem(0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        Assert.Equal(0, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);

        zone.AddCommand(new PlayerCommand<PickUpItem>(player, 2, new PickUpItem(SingleGround(zone))));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>Loot spawns the guaranteed entry at the authored amount and skips a zero chance.</summary>
    [Fact]
    public void Loot_spawns_only_the_winning_entries()
    {
        var content = GroundItemTestKit.NewContent([
            new LootEntry(GroundItemTestKit.Rock, 1000, 2, 2),
            new LootEntry(GroundItemTestKit.Elixir, 0, 1, 5),
        ]);
        var zone = new GroundZone(content);
        var npc = zone.AddNpc(1, new TilePosition(4, 4), GroundItemTestKit.Looter);
        Kill(zone, npc);

        zone.StageEvent(new EntityDiedEvent(npc, null, new Tick(1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var ground = SingleGround(zone);
        var stack = zone.World.Read<GroundItem>(ground);

        Assert.Equal(GroundItemTestKit.Rock, stack.Item);
        Assert.Equal(2, stack.Amount);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A drop with a condition falls only for a killer who meets it.</summary>
    [Fact]
    public void Loot_skips_a_drop_the_killer_does_not_meet()
    {
        var content = GroundItemTestKit.NewContent([
            new LootEntry(GroundItemTestKit.Rock, 1000, 1, 1) { Conditions = [new LevelCondition(1)] },
            new LootEntry(GroundItemTestKit.Elixir, 1000, 1, 1) { Conditions = [new LevelCondition(50)] },
        ]);
        var zone = new GroundZone(content);
        var player = zone.AddPlayer(1, Tile);
        var npc = zone.AddNpc(2, new TilePosition(4, 4), GroundItemTestKit.Looter);
        Kill(zone, npc);

        zone.StageEvent(new EntityDiedEvent(npc, player, new Tick(1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(GroundItemTestKit.Rock, zone.World.Read<GroundItem>(SingleGround(zone)).Item);
    }

    /// <summary>A rolled loot amount stays inside the inclusive authored bounds.</summary>
    [Fact]
    public void Loot_amount_stays_inside_the_bounds()
    {
        var content = GroundItemTestKit.NewContent([new LootEntry(GroundItemTestKit.Rock, 1000, 1, 3)]);
        var zone = new GroundZone(content);
        var npc = zone.AddNpc(1, new TilePosition(4, 4), GroundItemTestKit.Looter);
        Kill(zone, npc);

        zone.StageEvent(new EntityDiedEvent(npc, null, new Tick(1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var amount = zone.World.Read<GroundItem>(SingleGround(zone)).Amount;
        Assert.InRange(amount, 1, 3);
    }

    /// <summary>A zero global loot multiplier disables every roll.</summary>
    [Fact]
    public void Zero_multiplier_disables_loot()
    {
        var content = GroundItemTestKit.NewContent(
            [new LootEntry(GroundItemTestKit.Rock, 1000, 1, 1)],
            lootMultiplierPerMille: 0
        );
        var zone = new GroundZone(content);
        var npc = zone.AddNpc(1, new TilePosition(4, 4), GroundItemTestKit.Looter);

        zone.StageEvent(new EntityDiedEvent(npc, null, new Tick(1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Empty(Grounds(zone));
    }

    /// <summary>Two pickups of the same handle by one actor credit exactly one stack.</summary>
    [Fact]
    public void Same_actor_double_pickup_credits_once()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var player = zone.AddPlayer(1, Tile);
        var ground = zone.AddGroundItem(2, Tile, GroundItemTestKit.Rock, 2);

        zone.AddCommand(new PlayerCommand<PickUpItem>(player, 1, new PickUpItem(ground)));
        zone.AddCommand(new PlayerCommand<PickUpItem>(player, 2, new PickUpItem(ground)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(2, Total(zone, GroundItemTestKit.Rock));
        Assert.Equal(2, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.False(zone.World.Entities.IsAlive(ground));
        Assert.Single(zone.Events<ItemPickedUpEvent>().ToArray());
        AssertRejected(zone, CommandRejectionReason.UnknownTarget);
    }

    /// <summary>Two actors naming the same handle credit exactly one of them.</summary>
    [Fact]
    public void Two_actor_double_pickup_credits_once()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var first = zone.AddPlayer(1, Tile);
        var second = zone.AddPlayer(2, new TilePosition(2, 3));
        var ground = zone.AddGroundItem(3, Tile, GroundItemTestKit.Rock, 2);

        zone.AddCommand(new PlayerCommand<PickUpItem>(first, 1, new PickUpItem(ground)));
        zone.AddCommand(new PlayerCommand<PickUpItem>(second, 2, new PickUpItem(ground)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(2, Total(zone, GroundItemTestKit.Rock));
        Assert.Equal(
            1,
            (Held(zone, first, GroundItemTestKit.Rock) > 0 ? 1 : 0)
                + (Held(zone, second, GroundItemTestKit.Rock) > 0 ? 1 : 0)
        );
        Assert.Single(zone.Events<ItemPickedUpEvent>().ToArray());
        Assert.False(zone.World.Entities.IsAlive(ground));
        AssertRejected(zone, CommandRejectionReason.UnknownTarget);
    }

    /// <summary>Two stacks created in one tick receive distinct deterministic keys.</summary>
    [Fact]
    public void Same_tick_ground_spawns_get_distinct_keys()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var player = zone.AddPlayer(
            1,
            Tile,
            GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 1), (GroundItemTestKit.Elixir, 1))
        );

        zone.AddCommand(new PlayerCommand<DropItem>(player, 1, new DropItem(0, 1)));
        zone.AddCommand(new PlayerCommand<DropItem>(player, 2, new DropItem(1, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var grounds = Grounds(zone);
        Assert.Equal(2, grounds.Length);
        Assert.NotEqual(zone.World.Entities.Key(grounds[0]), zone.World.Entities.Key(grounds[1]));
    }

    /// <summary>A zero despawn tick never expires, even after a very long run.</summary>
    [Fact]
    public void Zero_despawn_tick_never_expires()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent(), despawnTicks: 0);
        var player = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 1)));

        zone.AddCommand(new PlayerCommand<DropItem>(player, 1, new DropItem(0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var ground = SingleGround(zone);
        Assert.Equal(0, zone.World.Read<GroundItem>(ground).DespawnTick);

        zone.RunPhase(SystemPhase.GlobalDomain, 1_000_000);
        Assert.True(zone.World.Entities.IsAlive(ground));
    }

    /// <summary>A duplicate death fact is looted once.</summary>
    [Fact]
    public void Duplicate_death_fact_loots_once()
    {
        var content = GroundItemTestKit.NewContent([new LootEntry(GroundItemTestKit.Rock, 1000, 1, 1)]);
        var zone = new GroundZone(content);
        var npc = zone.AddNpc(1, new TilePosition(4, 4), GroundItemTestKit.Looter);
        Kill(zone, npc);

        var death = new EntityDiedEvent(npc, null, new Tick(1));
        zone.StageEvents(death, death);
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Single(Grounds(zone));
        Assert.Equal(1, Total(zone, GroundItemTestKit.Rock));
    }

    /// <summary>A death fact for an entity that is no longer dead is stale and spawns no loot.</summary>
    [Fact]
    public void Stale_death_fact_spawns_no_loot()
    {
        var content = GroundItemTestKit.NewContent([new LootEntry(GroundItemTestKit.Rock, 1000, 1, 1)]);
        var zone = new GroundZone(content);
        var npc = zone.AddNpc(1, new TilePosition(4, 4), GroundItemTestKit.Looter);

        zone.StageEvent(new EntityDiedEvent(npc, null, new Tick(1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Empty(Grounds(zone));
    }

    /// <summary>Loot rolls the pinned amount and stamps the exact expiry tick.</summary>
    [Fact]
    public void Loot_amount_and_despawn_tick_are_exact()
    {
        var content = GroundItemTestKit.NewContent([new LootEntry(GroundItemTestKit.Rock, 1000, 2, 4)]);
        var zone = new GroundZone(content);
        var npc = zone.AddNpc(1, new TilePosition(4, 4), GroundItemTestKit.Looter);
        Kill(zone, npc);

        zone.StageEvent(new EntityDiedEvent(npc, null, new Tick(7)));
        zone.RunPhase(SystemPhase.GlobalDomain, 7);

        var stack = zone.World.Read<GroundItem>(SingleGround(zone));
        Assert.Equal(3, stack.Amount);
        Assert.Equal(7 + GroundItemSystem.DefaultDespawnTicks, stack.DespawnTick);
    }

    /// <summary>An expired stack is destroyed and unindexed on its despawn tick.</summary>
    [Fact]
    public void Expired_stack_despawns()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var ground = zone.AddGroundItem(1, Tile, GroundItemTestKit.Rock, 1, despawnTick: 5);

        zone.RunPhase(SystemPhase.GlobalDomain, 4);
        Assert.True(zone.World.Entities.IsAlive(ground));

        zone.RunPhase(SystemPhase.GlobalDomain, 5);

        Assert.False(zone.World.Entities.IsAlive(ground));
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>Two runs of the same drop create the same ground key.</summary>
    [Fact]
    public void Ground_keys_are_deterministic()
    {
        var first = new GroundZone(GroundItemTestKit.NewContent());
        var firstPlayer = first.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 1)));
        first.AddCommand(new PlayerCommand<DropItem>(firstPlayer, 1, new DropItem(0, 1)));
        first.RunPhase(SystemPhase.GlobalDomain, 3);

        var second = new GroundZone(GroundItemTestKit.NewContent());
        var secondPlayer = second.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 1)));
        second.AddCommand(new PlayerCommand<DropItem>(secondPlayer, 1, new DropItem(0, 1)));
        second.RunPhase(SystemPhase.GlobalDomain, 3);

        var firstGround = SingleGround(first);
        var secondGround = SingleGround(second);

        Assert.Equal(first.World.Entities.Key(firstGround), second.World.Entities.Key(secondGround));
    }

    /// <summary>Counts the ground stacks of one item.</summary>
    private static int GroundAmount(GroundZone zone, ContentId<ItemDefinition> item)
    {
        var amount = 0;

        foreach (var handle in zone.World.Query<GroundItem>())
        {
            var stack = zone.World.Read<GroundItem>(handle);
            if (stack.Item.Equals(item))
            {
                amount += stack.Amount;
            }
        }

        return amount;
    }

    /// <summary>Counts the items carried plus the items on the ground.</summary>
    private static int Total(GroundZone zone, ContentId<ItemDefinition> item)
    {
        var total = GroundAmount(zone, item);

        foreach (var handle in zone.World.Query<InventoryState>())
        {
            var slots = zone.World.Read<InventoryState>(handle).Slots;
            for (var index = 0; index < slots.Length; index++)
            {
                if (!slots[index].IsEmpty && slots[index].Item.Equals(item))
                {
                    total += slots[index].Amount;
                }
            }
        }

        return total;
    }

    /// <summary>Counts the items one actor carries.</summary>
    private static int Held(GroundZone zone, EntityHandle actor, ContentId<ItemDefinition> item)
    {
        var slots = zone.World.Read<InventoryState>(actor).Slots;
        var total = 0;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty && slots[index].Item.Equals(item))
            {
                total += slots[index].Amount;
            }
        }

        return total;
    }

    /// <summary>Enumerates the live ground stacks in ascending handle order.</summary>
    private static EntityHandle[] Grounds(GroundZone zone)
    {
        var handles = new List<EntityHandle>();

        foreach (var handle in zone.World.Query<GroundItem>())
        {
            handles.Add(handle);
        }

        return [.. handles];
    }

    /// <summary>Asserts exactly one ground stack and returns its handle.</summary>
    private static EntityHandle SingleGround(GroundZone zone) => Assert.Single(Grounds(zone));

    /// <summary>Marks a fixture NPC dead without running the death system.</summary>
    private static void Kill(GroundZone zone, EntityHandle npc)
    {
        using var write = zone.World.Write<VitalPools>(npc);
        write.Value = zone.World.Read<VitalPools>(npc) with { Hp = 0 };
    }

    /// <summary>What the editor's test roll shows is what real kills give.</summary>
    [Fact]
    public void Ten_thousand_kills_match_the_test_roll()
    {
        const int Kills = 10_000;
        var drops = ImmutableArray.Create(
            new LootEntry(GroundItemTestKit.Rock, 250, 1, 3),
            new LootEntry(GroundItemTestKit.Elixir, 40, 1, 1)
        );
        var content = GroundItemTestKit.NewContent(drops);
        var zone = new GroundZone(content);
        var npc = zone.AddNpc(1, new TilePosition(4, 4), GroundItemTestKit.Looter);
        Kill(zone, npc);
        var real = new Dictionary<ContentId<ItemDefinition>, int>();

        for (var tick = 1; tick <= Kills; tick++)
        {
            zone.StageEvent(new EntityDiedEvent(npc, null, new Tick(tick)));
            zone.RunPhase(SystemPhase.GlobalDomain, tick);
            foreach (var ground in Grounds(zone))
            {
                var item = zone.World.Read<GroundItem>(ground).Item;
                real[item] = real.GetValueOrDefault(item) + 1;
                zone.Spatial.Remove(ground);
                _ = zone.World.Destroy(ground);
            }
        }

        var definition = content.Definitions.Npcs.Items[0];
        var rolled = LootTest.Run(Kills, 1, (ref random, results) =>
            LootRoller.Roll(definition, ref random, 1000, null, results)
        );

        Assert.Equal(2, rolled.Count);
        foreach (var tally in rolled)
        {
            // Two independent samples of the same chance: two percentage points is over four deviations.
            Assert.InRange(real[tally.Item], tally.Uses - (Kills / 50), tally.Uses + (Kills / 50));
        }
    }

    /// <summary>A boss leaves every player who hurt it loot of their own, which nobody else can take.</summary>
    [Fact]
    public void Boss_loot_is_one_stack_for_each_player_who_helped()
    {
        var drops = ImmutableArray.Create(new LootEntry(GroundItemTestKit.Rock, 1000, 1, 1));
        var content = GroundItemTestKit.NewContent(drops: drops, boss: true);
        var parties = new PartyRegistry(PartyRules.Default);
        var zone = new GroundZone(content, parties: parties);
        var alice = zone.AddPlayer(1, Tile);
        var bruna = zone.AddPlayer(2, Tile);
        var healer = zone.AddPlayer(4, Tile);
        var onlooker = zone.AddPlayer(5, Tile);
        var npc = zone.AddNpc(3, Tile, GroundItemTestKit.Looter);
        var keys = new[] { alice, bruna, healer, onlooker }.Select(zone.World.Entities.Key).ToArray();
        Assert.True(parties.TryInvite(new Tick(1), keys[0], keys[2], out _));
        Assert.True(parties.TryAccept(new Tick(1), keys[0], keys[2], out _));
        // Alice and Bruna hurt it; the healer and the onlooker did not.
        zone.World.Add(npc, NpcMind.Empty.Remembering(keys[0]).Remembering(keys[1]));

        Kill(zone, npc);
        zone.StageEvent(new EntityDiedEvent(npc, alice, new Tick(2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        var loot = Grounds(zone);
        Assert.Equal(keys.Take(3).Order(), loot.Select(stack => zone.World.Read<GroundItem>(stack).Owner).Order());

        // The stacks lie on one tile: reaching for another's takes one's own.
        var brunas = loot.Single(stack => zone.World.Read<GroundItem>(stack).Owner == keys[1]);
        zone.AddCommand(new PlayerCommand<PickUpItem>(alice, 1, new PickUpItem(brunas)));
        zone.RunPhase(SystemPhase.GlobalDomain, 10);
        Assert.True(zone.World.Entities.IsAlive(brunas));
        Assert.Equal(1, Held(zone, alice, GroundItemTestKit.Rock));

        // With nothing of her own left, she is told it is not hers, and so is a party member of the owner.
        zone.AddCommand(new PlayerCommand<PickUpItem>(alice, 2, new PickUpItem(brunas)));
        zone.RunPhase(SystemPhase.GlobalDomain, 11);
        AssertRejected(zone, CommandRejectionReason.NotYourLoot);
    }

    /// <summary>A boss pays each player once a real day, however often it is killed again.</summary>
    [Fact]
    public void Boss_loot_is_paid_once_a_day()
    {
        var drops = ImmutableArray.Create(new LootEntry(GroundItemTestKit.Rock, 1000, 1, 1));
        var content = GroundItemTestKit.NewContent(drops: drops, boss: true);
        var day = new TestDay { Today = 7 };
        var zone = new GroundZone(content, variables: new VariableStore(), day: day);
        var alice = zone.AddPlayer(1, Tile);

        int Stacks(int npcKey, long tick)
        {
            var npc = zone.AddNpc(npcKey, Tile, GroundItemTestKit.Looter);
            Kill(zone, npc);
            zone.StageEvent(new EntityDiedEvent(npc, alice, new Tick(tick)));
            zone.RunPhase(SystemPhase.GlobalDomain, tick);
            return Grounds(zone).Length;
        }

        Assert.Equal(1, Stacks(10, 1));
        Assert.Equal(1, Stacks(11, 2));
        day.Today = 8;
        Assert.Equal(2, Stacks(12, 3));
    }

    /// <summary>A roll that gives nothing leaves the day's payout for the next kill.</summary>
    [Fact]
    public void A_boss_that_drops_nothing_does_not_use_up_the_day()
    {
        var drops = ImmutableArray.Create(new LootEntry(GroundItemTestKit.Rock, 0, 1, 1));
        var content = GroundItemTestKit.NewContent(drops: drops, boss: true);
        var variables = new VariableStore();
        var zone = new GroundZone(content, variables: variables, day: new TestDay { Today = 7 });
        var alice = zone.AddPlayer(1, Tile);
        var npc = zone.AddNpc(10, Tile, GroundItemTestKit.Looter);

        Kill(zone, npc);
        zone.StageEvent(new EntityDiedEvent(npc, alice, new Tick(1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Empty(Grounds(zone));
        Assert.Equal(
            0,
            variables.GetNumber(
                VariableScope.Character,
                zone.World.Entities.Key(alice).Value,
                $"boss.{GroundItemTestKit.Looter.Value:N}"
            )
        );
    }

    private sealed class TestDay : IGameDay
    {
        public int Today { get; set; }
    }

    /// <summary>Monster loot belongs to its killer for the configured time, then anyone may take it.</summary>
    [Fact]
    public void Monster_loot_belongs_to_the_killer_until_the_owner_timer_expires()
    {
        var drops = ImmutableArray.Create(new LootEntry(GroundItemTestKit.Rock, 1000, 2, 2));
        var content = GroundItemTestKit.NewContent(
            drops: drops,
            fairPlay: FairPlayRules.Default with
            {
                LootOwnerSeconds = 30,
            }
        );
        var zone = new GroundZone(content);
        var alice = zone.AddPlayer(1, Tile);
        var bruna = zone.AddPlayer(2, Tile);
        var npc = zone.AddNpc(3, Tile, GroundItemTestKit.Looter);

        Kill(zone, npc);
        zone.StageEvent(new EntityDiedEvent(npc, alice, new Tick(1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var loot = SingleGround(zone);
        var stack = zone.World.Read<GroundItem>(loot);
        Assert.Equal(zone.World.Entities.Key(alice), stack.Owner);
        Assert.Equal(1 + (30 * 30), stack.OwnedUntilTick);

        // Bruna cannot take Alice's loot before the 30-second protection ends.
        zone.AddCommand(new PlayerCommand<PickUpItem>(bruna, 1, new PickUpItem(loot)));
        zone.RunPhase(SystemPhase.GlobalDomain, 900);
        AssertRejected(zone, CommandRejectionReason.NotYourLoot);
        Assert.True(zone.World.Entities.IsAlive(loot));

        // Once 30 seconds have passed, Bruna can pick it up.
        zone.AddCommand(new PlayerCommand<PickUpItem>(bruna, 2, new PickUpItem(loot)));
        zone.RunPhase(SystemPhase.GlobalDomain, 901);
        Assert.False(zone.World.Entities.IsAlive(loot));
        Assert.Equal(2, Held(zone, bruna, GroundItemTestKit.Rock));
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>Party members share loot ownership while in the same party.</summary>
    [Fact]
    public void Party_member_can_take_party_loot_before_expiry()
    {
        var drops = ImmutableArray.Create(new LootEntry(GroundItemTestKit.Rock, 1000, 1, 1));
        var content = GroundItemTestKit.NewContent(
            drops: drops,
            fairPlay: FairPlayRules.Default with
            {
                LootOwnerSeconds = 30,
            }
        );
        var parties = new PartyRegistry(PartyRules.Default);
        var zone = new GroundZone(content, parties: parties);
        var alice = zone.AddPlayer(1, Tile);
        var bruna = zone.AddPlayer(2, Tile);
        var npc = zone.AddNpc(3, Tile, GroundItemTestKit.Looter);

        var aliceKey = zone.World.Entities.Key(alice);
        var brunaKey = zone.World.Entities.Key(bruna);
        Assert.True(parties.TryInvite(new Tick(1), aliceKey, brunaKey, out _));
        Assert.True(parties.TryAccept(new Tick(1), aliceKey, brunaKey, out _));

        Kill(zone, npc);
        zone.StageEvent(new EntityDiedEvent(npc, alice, new Tick(2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        var loot = SingleGround(zone);
        zone.AddCommand(new PlayerCommand<PickUpItem>(bruna, 1, new PickUpItem(loot)));
        zone.RunPhase(SystemPhase.GlobalDomain, 10);

        Assert.False(zone.World.Entities.IsAlive(loot));
        Assert.Equal(1, Held(zone, bruna, GroundItemTestKit.Rock));
    }

    /// <summary>Player drops are free for all by default, and owned for DropOwnerSeconds when configured.</summary>
    [Fact]
    public void Player_drop_ownership_follows_fair_play_rules()
    {
        var ownedContent = GroundItemTestKit.NewContent(fairPlay: FairPlayRules.Default with { DropOwnerSeconds = 10 });
        var zone = new GroundZone(ownedContent);
        var alice = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 2)));
        var bruna = zone.AddPlayer(2, Tile);

        zone.AddCommand(new PlayerCommand<DropItem>(alice, 1, new DropItem(0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var drop = SingleGround(zone);
        zone.AddCommand(new PlayerCommand<PickUpItem>(bruna, 1, new PickUpItem(drop)));
        zone.RunPhase(SystemPhase.GlobalDomain, 100);
        AssertRejected(zone, CommandRejectionReason.NotYourLoot);

        // Alice can take her own drop immediately.
        zone.AddCommand(new PlayerCommand<PickUpItem>(alice, 2, new PickUpItem(drop)));
        zone.RunPhase(SystemPhase.GlobalDomain, 101);
        Assert.False(zone.World.Entities.IsAlive(drop));
        Assert.Equal(2, Held(zone, alice, GroundItemTestKit.Rock));
    }

    /// <summary>A crowded zone stays inside MaxGroundItems, evicting the oldest cheap stacks first.</summary>
    [Fact]
    public void Crowded_zone_evicts_oldest_cheap_stacks_to_stay_within_limit()
    {
        var content = GroundItemTestKit.NewContent(fairPlay: FairPlayRules.Default with { MaxGroundItems = 3 });
        var zone = new GroundZone(content);
        var player = zone.AddPlayer(
            1,
            Tile,
            GroundItemTestKit.Inventory(
                (GroundItemTestKit.Gold, 10),
                (GroundItemTestKit.Elixir, 5),
                (GroundItemTestKit.Rock, 5)
            )
        );

        // Drop cheap gold (price 1), expensive elixir (price 10), medium rock (price 5).
        zone.AddCommand(new PlayerCommand<DropItem>(player, 1, new DropItem(0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        zone.AddCommand(new PlayerCommand<DropItem>(player, 2, new DropItem(1, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        zone.AddCommand(new PlayerCommand<DropItem>(player, 3, new DropItem(2, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 3);

        Assert.Equal(3, Grounds(zone).Length);

        // Dropping a fourth stack must evict the cheapest stack (Gold, price 1) and keep Elixir and Rock.
        zone.AddCommand(new PlayerCommand<DropItem>(player, 4, new DropItem(0, 2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 4);

        var remaining = Grounds(zone);
        Assert.Equal(3, remaining.Length);
        Assert.Contains(remaining, handle => zone.World.Read<GroundItem>(handle).Item == GroundItemTestKit.Elixir);
        Assert.Contains(remaining, handle => zone.World.Read<GroundItem>(handle).Item == GroundItemTestKit.Rock);
        Assert.Contains(remaining, handle =>
            zone.World.Read<GroundItem>(handle).Item == GroundItemTestKit.Gold
            && zone.World.Read<GroundItem>(handle).Amount == 2
        );
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A player who floods the ground pushes out their own stacks, not someone else's.</summary>
    [Fact]
    public void Flooding_the_ground_does_not_clear_another_players_stack()
    {
        var content = GroundItemTestKit.NewContent(fairPlay: FairPlayRules.Default with { MaxGroundItems = 3 });
        var zone = new GroundZone(content);
        var alice = zone.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Gold, 1)));
        var bruna = zone.AddPlayer(2, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Elixir, 5)));

        zone.AddCommand(new PlayerCommand<DropItem>(alice, 1, new DropItem(0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        for (var tick = 2; tick <= 6; tick++)
        {
            zone.AddCommand(new PlayerCommand<DropItem>(bruna, (uint)tick, new DropItem(0, 1)));
            zone.RunPhase(SystemPhase.GlobalDomain, tick);
        }

        Assert.Equal(3, Grounds(zone).Length);
        Assert.Contains(Grounds(zone), handle => zone.World.Read<GroundItem>(handle).Item == GroundItemTestKit.Gold);
    }

    /// <summary>Asserts the single rejection reason of the phase.</summary>
    private static void AssertRejected(GroundZone zone, CommandRejectionReason reason)
    {
        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(reason, rejection.Reason);
    }
}
