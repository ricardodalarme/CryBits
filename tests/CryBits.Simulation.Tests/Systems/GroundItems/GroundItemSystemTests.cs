using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.GroundItems;
using CryBits.Simulation.Tests.Systems.Inventory;
using System.Collections.Immutable;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.GroundItems;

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

        zone.AddCommand(new DropItemCommand(player, 1, 0, 2));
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

        zone.AddCommand(new PickupItemCommand(player, 1, ground));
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

        zone.AddCommand(new PickupItemCommand(player, 1, ground));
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
        var player = zone.AddPlayer(
            1,
            Tile,
            GroundItemTestKit.Full(GroundItemTestKit.Rock, 5));
        var ground = zone.AddGroundItem(2, Tile, GroundItemTestKit.Rock, 1);
        var before = zone.World.Read<InventoryState>(player);

        zone.AddCommand(new PickupItemCommand(player, 1, ground));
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

        zone.AddCommand(new DropItemCommand(player, 1, 0, 2));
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

        zone.AddCommand(new DropItemCommand(owner, 1, 0, 2));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        var ground = SingleGround(zone);
        var drop = Assert.Single(custody.Drops);
        Assert.Equal(zone.World.Entities.Key(owner), drop.Owner);
        Assert.Equal(zone.World.Entities.Key(ground), drop.GroundItem);
        Assert.Equal(1, drop.OwnerInventory.GetSlot(0).Amount);

        zone.AddCommand(new PickupItemCommand(picker, 2, ground));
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

        zone.AddCommand(new DropItemCommand(owner, 1, 0, 2));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        var ground = SingleGround(zone);

        zone.AddCommand(new DropItemCommand(owner, 2, 0, 1));
        zone.AddCommand(new PickupItemCommand(picker, 3, ground));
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

        zone.AddCommand(new DropItemCommand(owner, 1, 0, 1));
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

        zone.AddCommand(new DropItemCommand(owner, 1, 0, 2));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var drop = Assert.Single(custody.Drops);
        Assert.Equal(5, drop.MaxStack);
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
        var player = zone.AddPlayer(
            1,
            Tile,
            GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 2)));
        var ground = zone.AddGroundItem(2, Tile, GroundItemTestKit.Rock, 4);

        zone.AddCommand(new PickupItemCommand(player, 1, ground));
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

        zone.AddCommand(new DropItemCommand(player, 1, 0, 2));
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

        zone.AddCommand(new DropItemCommand(player, 1, 0, 1));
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
            new ShopSession(GroundItemTestKit.Market, Open: true));

        zone.AddCommand(new DropItemCommand(player, 1, 0, 1));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        Assert.Equal(0, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);

        zone.AddCommand(new PickupItemCommand(player, 2, SingleGround(zone)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>Loot spawns the guaranteed entry at the authored amount and skips a zero chance.</summary>
    [Fact]
    public void Loot_spawns_only_the_winning_entries()
    {
        var content = GroundItemTestKit.NewContent(
        [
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
            lootMultiplierPerMille: 0);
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

        zone.AddCommand(new PickupItemCommand(player, 1, ground));
        zone.AddCommand(new PickupItemCommand(player, 2, ground));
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

        zone.AddCommand(new PickupItemCommand(first, 1, ground));
        zone.AddCommand(new PickupItemCommand(second, 2, ground));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(2, Total(zone, GroundItemTestKit.Rock));
        Assert.Equal(
            1,
            (Held(zone, first, GroundItemTestKit.Rock) > 0 ? 1 : 0)
            + (Held(zone, second, GroundItemTestKit.Rock) > 0 ? 1 : 0));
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
            GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 1), (GroundItemTestKit.Elixir, 1)));

        zone.AddCommand(new DropItemCommand(player, 1, 0, 1));
        zone.AddCommand(new DropItemCommand(player, 2, 1, 1));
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

        zone.AddCommand(new DropItemCommand(player, 1, 0, 1));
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
        first.AddCommand(new DropItemCommand(firstPlayer, 1, 0, 1));
        first.RunPhase(SystemPhase.GlobalDomain, 3);

        var second = new GroundZone(GroundItemTestKit.NewContent());
        var secondPlayer = second.AddPlayer(1, Tile, GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 1)));
        second.AddCommand(new DropItemCommand(secondPlayer, 1, 0, 1));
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
        using var write = zone.World.Write<VitalsComponent>(npc);
        write.Value = zone.World.Read<VitalsComponent>(npc) with { Hp = 0 };
    }

    /// <summary>Asserts the single rejection reason of the phase.</summary>
    private static void AssertRejected(GroundZone zone, CommandRejectionReason reason)
    {
        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(reason, rejection.Reason);
    }
}
