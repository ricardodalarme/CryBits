using CryBits.Contracts.Common;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Progression;
using CryBits.Simulation.Equipment;
using CryBits.Simulation.Hotbar;
using CryBits.Simulation.Shops;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
using CryBits.Simulation.Scheduling;
using VitalsComponent = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Simulation.Tests.Systems.Inventory;

/// <summary>
/// Command-level coverage of the inventory system: use, drop, pickup, reservations, and conservation.
/// </summary>
public sealed class InventorySystemTests
{
    /// <summary>The W4-H systems form an unambiguous plan with the core systems.</summary>
    [Fact]
    public void Graph_accepts_the_inventory_domain_plan()
    {
        var zone = Zone();

        var hotbar = IndexOf<HotbarSystem>(zone);
        var inventory = IndexOf<CryBits.Simulation.Inventory.InventorySystem>(zone);
        var equipment = IndexOf<EquipmentSystem>(zone);
        var shops = IndexOf<ShopSystem>(zone);

        Assert.True(hotbar >= 0 && inventory >= 0 && equipment >= 0 && shops >= 0);
        Assert.True(hotbar < inventory);
        Assert.True(inventory < equipment);
        Assert.True(equipment < shops);

        // Every read-after-write pair is explicitly ordered: no hazard remains, not only no ambiguity.
        Assert.Empty(zone.Graph.ReadWriteHazards);
    }

    /// <summary>A consumable applies its vital effects and consumes exactly one unit.</summary>
    [Fact]
    public void Use_consumable_applies_effects_and_consumes_one()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 50,
            mp: 10,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 2)));

        zone.AddCommand(new UseItemCommand(player, 1, 0));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(1, inventory.GetSlot(0).Amount);
        Assert.Equal(new VitalsComponent(70, 20, 100, 50), zone.World.Read<VitalsComponent>(player));

        var used = zone.Events<ItemUsedEvent>();
        Assert.Equal(1, used.Length);
        Assert.Equal(player, used[0].Entity);
        Assert.Equal(0, used[0].Slot);
        Assert.Equal(1u, used[0].Tick.Value);

        var experience = zone.Events<ExperienceAwardedEvent>();
        Assert.Equal(1, experience.Length);
        Assert.Equal(25, experience[0].Amount);
    }

    /// <summary>Applied effects clamp into the current pool instead of overflowing the maximum.</summary>
    [Fact]
    public void Use_consumable_clamps_at_the_maximum()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 95,
            mp: 48,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        zone.AddCommand(new UseItemCommand(player, 1, 0));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(new VitalsComponent(100, 50, 100, 50), zone.World.Read<VitalsComponent>(player));
    }

    /// <summary>The experience award reaches the leveling system in the same tick's post phase.</summary>
    [Fact]
    public void Use_consumable_awards_experience_through_leveling()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 50,
            mp: 10,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        zone.AddCommand(new UseItemCommand(player, 1, 0));
        zone.RunPhase(SystemPhase.Simulation, 1);
        zone.RunPhase(SystemPhase.PostSimulation, 1);

        Assert.Equal(25, zone.World.Read<ProgressionState>(player).Experience);
        Assert.Equal(1, zone.World.Read<ProgressionState>(player).Level);
    }

    /// <summary>Using an equipment item routes to the equipment system in the same tick.</summary>
    [Fact]
    public void Use_equipment_routes_to_equipment_same_tick()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)));

        zone.AddCommand(new UseItemCommand(player, 1, 0));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.True(zone.World.Read<InventoryState>(player).GetSlot(0).IsEmpty);
        Assert.Equal(
            new ItemStack(InventoryTestKit.Sword, 1),
            zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon));
        Assert.Equal(1, zone.Events<ItemEquippedEvent>().Length);
        Assert.Equal(0, zone.Events<ItemUsedEvent>().Length);
    }

    /// <summary>Using an empty slot is rejected without a write.</summary>
    [Fact]
    public void Use_empty_slot_is_rejected()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1));

        zone.AddCommand(new UseItemCommand(player, 1, 3));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.True(zone.World.Read<InventoryState>(player).Equals(InventoryState.Empty));
    }

    /// <summary>An item that has no use action is rejected and kept.</summary>
    [Fact]
    public void Use_material_is_rejected()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)));

        zone.AddCommand(new UseItemCommand(player, 1, 0));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(2, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A dead actor cannot use an item.</summary>
    [Fact]
    public void Dead_actor_cannot_use_an_item()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 0,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        zone.AddCommand(new UseItemCommand(player, 1, 0));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A trade reservation blocks the addressed slot.</summary>
    [Fact]
    public void Reserved_slot_blocks_use()
    {
        var zone = Zone(new StubReservations(0));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        zone.AddCommand(new UseItemCommand(player, 1, 0));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.ReservationConflict);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.Equal(0, zone.Events<ItemUsedEvent>().Length);
    }

    /// <summary>Every command type resolves in a single phase with no delayed settlement.</summary>
    [Fact]
    public void Two_uses_in_one_tick_apply_in_order()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 10,
            mp: 0,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 3)));

        zone.AddCommand(new UseItemCommand(player, 1, 0));
        zone.AddCommand(new UseItemCommand(player, 2, 0));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.Equal(new VitalsComponent(50, 20, 100, 50), zone.World.Read<VitalsComponent>(player));
        Assert.Equal(2, zone.Events<ItemUsedEvent>().Length);
        Assert.Equal(2, zone.Events<ExperienceAwardedEvent>().Length);
    }

    /// <summary>Builds a zone with the standard fixture content.</summary>

    /// <summary>A game's bag size limits where a stack can be moved.</summary>
    [Fact]
    public void Moving_past_the_end_of_the_bag_is_rejected()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        zone.AddCommand(new MoveItemCommand(player, 1, 0, 30, 1));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    private static InventoryZone Zone(StubReservations? reservations = null) =>
        InventoryTestKit.NewZone(InventoryTestKit.NewContent(), reservations);

    /// <summary>Asserts the last phase emitted exactly one rejection with the given reason.</summary>
    private static void AssertRejected(InventoryZone zone, CommandRejectionReason expected)
    {
        var rejections = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejections.Length);
        Assert.Equal(expected, rejections[0].Reason);
    }

    /// <summary>Finds one system in the validated plan.</summary>
    private static int IndexOf<TSystem>(InventoryZone zone)
    {
        var systems = zone.Graph.Systems;

        for (var index = 0; index < systems.Count; index++)
        {
            if (systems[index].SystemType == typeof(TSystem))
            {
                return index;
            }
        }

        return -1;
    }
}
