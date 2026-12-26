using CryBits.Contracts.Modules;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Tests.Systems.Inventory;

/// <summary>
/// Coverage of the equipment system: swaps, unequip placement, restrictions, and derived vitals.
/// </summary>
public sealed class EquipmentSystemTests
{
    /// <summary>Equipping moves one unit out of the inventory and into the authored slot.</summary>
    [Fact]
    public void Equip_moves_the_item_into_its_slot()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.True(zone.World.Read<InventoryState>(player).GetSlot(0).IsEmpty);
        Assert.Equal(
            new ItemStack(InventoryTestKit.Sword, 1),
            zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon));

        var equipped = zone.Events<ItemEquippedEvent>();
        Assert.Equal(1, equipped.Length);
        Assert.Equal(EquipmentSlot.Weapon, equipped[0].Slot);
    }

    /// <summary>The previously worn item returns to the emptied source slot.</summary>
    [Fact]
    public void Equip_swaps_the_previous_item_into_the_source_slot()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)),
            equipment: EquipmentState.Empty.With(
                EquipmentSlot.Weapon,
                new ItemStack(InventoryTestKit.MageStaff, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(
            new ItemStack(InventoryTestKit.Sword, 1),
            zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon));
        Assert.Equal(
            new ItemStack(InventoryTestKit.MageStaff, 1),
            zone.World.Read<InventoryState>(player).GetSlot(0));
    }

    /// <summary>A partially consumed source stack keeps its remainder and frees a slot for the swap.</summary>
    [Fact]
    public void Equip_swaps_a_stacked_source_into_the_first_free_slot()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 2)),
            equipment: EquipmentState.Empty.With(
                EquipmentSlot.Weapon,
                new ItemStack(InventoryTestKit.MageStaff, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(1, inventory.GetSlot(0).Amount);
        Assert.Equal(new ItemStack(InventoryTestKit.MageStaff, 1), inventory.GetSlot(1));
    }

    /// <summary>When the swap needs a free slot and none exists, nothing changes.</summary>
    [Fact]
    public void Equip_rejects_a_swap_without_a_free_slot()
    {
        var inventory = InventoryTestKit.Full(InventoryTestKit.Plate);
        inventory = inventory.WithSlot(0, new ItemStack(InventoryTestKit.Sword, 2));

        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            equipment: EquipmentState.Empty.With(
                EquipmentSlot.Weapon,
                new ItemStack(InventoryTestKit.MageStaff, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InventoryFull);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(
            new ItemStack(InventoryTestKit.MageStaff, 1),
            zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon));
        Assert.Equal(0, zone.Events<ItemEquippedEvent>().Length);
    }

    /// <summary>An item restricted to another class cannot be equipped.</summary>
    [Fact]
    public void Equip_rejects_a_class_restriction()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.MageStaff, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.Unauthorized);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
        Assert.True(zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon).IsEmpty);
    }

    /// <summary>A non-equipment item cannot be equipped.</summary>
    [Fact]
    public void Equip_rejects_a_non_equipment_item()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Rock, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A reserved source slot cannot be equipped.</summary>
    [Fact]
    public void Equip_rejects_a_reserved_source_slot()
    {
        var zone = Zone(new StubReservations(0));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.ReservationConflict);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A dead actor cannot equip.</summary>
    [Fact]
    public void Dead_actor_cannot_equip()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 0,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>Equipping recomputes the derived maxima from the new modifiers.</summary>
    [Fact]
    public void Equip_recomputes_derived_maximum_vitals()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 100,
            mp: 50,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        // Class base 100/50, class endurance 4, intelligence 3, sword endurance +3.
        Assert.Equal(new VitalPools(100, 50, 107, 53), zone.World.Read<VitalPools>(player));
    }

    /// <summary>A negative modifier lowers the maximum and clamps the current pool.</summary>
    [Fact]
    public void Equip_clamps_current_vitals_when_the_maximum_drops()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 100,
            mp: 50,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.CursedCharm, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        // 100 base + 4 class endurance - 10 charm endurance = 94.
        Assert.Equal(new VitalPools(94, 50, 94, 53), zone.World.Read<VitalPools>(player));
    }

    /// <summary>A growing maximum does not heal the current pool.</summary>
    [Fact]
    public void Equip_growing_the_maximum_does_not_heal_the_current_pool()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 50,
            mp: 50,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)));

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(new VitalPools(50, 50, 107, 53), zone.World.Read<VitalPools>(player));
    }

    /// <summary>Unequipping returns the worn item to the first free slot.</summary>
    [Fact]
    public void Unequip_moves_the_item_to_the_first_free_slot()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 5)),
            equipment: EquipmentState.Empty.With(
                EquipmentSlot.Weapon,
                new ItemStack(InventoryTestKit.Sword, 1)));

        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 1, new UnequipItem(EquipmentSlot.Weapon, -1)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(new ItemStack(InventoryTestKit.Gold, 5), inventory.GetSlot(0));
        Assert.Equal(new ItemStack(InventoryTestKit.Sword, 1), inventory.GetSlot(1));
        Assert.True(zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon).IsEmpty);

        var unequipped = zone.Events<ItemUnequippedEvent>();
        Assert.Equal(1, unequipped.Length);
        Assert.Equal(EquipmentSlot.Weapon, unequipped[0].Slot);
    }

    /// <summary>Unequipping without inventory room leaves both components unchanged.</summary>
    [Fact]
    public void Unequip_without_space_is_rejected()
    {
        var inventory = InventoryTestKit.Full(InventoryTestKit.Plate);
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            equipment: EquipmentState.Empty.With(
                EquipmentSlot.Weapon,
                new ItemStack(InventoryTestKit.Sword, 1)));

        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 1, new UnequipItem(EquipmentSlot.Weapon, -1)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InventoryFull);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(
            new ItemStack(InventoryTestKit.Sword, 1),
            zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon));
        Assert.Equal(0, zone.Events<ItemUnequippedEvent>().Length);
    }

    /// <summary>Unequipping an empty slot is rejected.</summary>
    [Fact]
    public void Unequip_empty_slot_is_rejected()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1));

        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 1, new UnequipItem(EquipmentSlot.Armor, -1)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
    }

    /// <summary>Unequipping restores the class-only derived maximum.</summary>
    [Fact]
    public void Unequip_recomputes_derived_maximum_vitals()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 107,
            mp: 53,
            maxHp: 107,
            maxMp: 53,
            equipment: EquipmentState.Empty.With(
                EquipmentSlot.Weapon,
                new ItemStack(InventoryTestKit.Sword, 1)));

        zone.AddCommand(new PlayerCommand<UnequipItem>(player, 1, new UnequipItem(EquipmentSlot.Weapon, -1)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        // 100 base + 4 class endurance, 50 base + 3 class intelligence; the current 107 clamps to 104.
        Assert.Equal(new VitalPools(104, 53, 104, 53), zone.World.Read<VitalPools>(player));
    }

    /// <summary>Builds a zone with the standard fixture content.</summary>
    private static InventoryZone Zone(StubReservations? reservations = null) =>
        InventoryTestKit.NewZone(InventoryTestKit.NewContent(), reservations);

    /// <summary>Asserts the last phase emitted exactly one rejection with the given reason.</summary>
    private static void AssertRejected(InventoryZone zone, CommandRejectionReason expected)
    {
        var rejections = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejections.Length);
        Assert.Equal(expected, rejections[0].Reason);
    }
}
