using CryBits.Contracts.Modules;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Server.Hotbar;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Tests.Systems.Inventory;

/// <summary>
/// Coverage of the hotbar system: assignment, identity resolution, and same-tick routing.
/// </summary>
public sealed class HotbarSystemTests
{
    /// <summary>A player binds the item of a slot and clears it again; an empty slot cannot be bound.</summary>
    [Fact]
    public void Bind_commands_set_and_clear_a_position()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 2)));

        zone.AddCommand(new PlayerCommand<BindHotbar>(player, 1, new BindHotbar(3, 0)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal(InventoryTestKit.Elixir, zone.World.Read<HotbarState>(player).Get(3).Item);

        zone.AddCommand(new PlayerCommand<BindHotbar>(player, 2, new BindHotbar(3, BindHotbar.Clear)));
        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.True(zone.World.Read<HotbarState>(player).Get(3).IsEmpty);

        zone.AddCommand(new PlayerCommand<BindHotbar>(player, 3, new BindHotbar(3, 9)));
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
    }

    /// <summary>An inventory binding resolves by identity and routes a use in the same tick.</summary>
    [Fact]
    public void Inventory_binding_routes_a_use_in_the_same_tick()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 50,
            mp: 10,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 5), (InventoryTestKit.Elixir, 1)));

        Assert.True(HotbarSystem.TryAssign(
            zone.World,
            player,
            0,
            InventoryTestKit.Elixir,
            SlotType.Inventory,
            out var assignReason));
        Assert.Equal(CommandRejectionReason.InvalidState, assignReason);

        zone.AddCommand(new PlayerCommand<UseHotbar>(player, 1, new UseHotbar(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.True(zone.World.Read<InventoryState>(player).GetSlot(1).IsEmpty);
        Assert.Equal(new VitalPools(70, 20, 100, 50), zone.World.Read<VitalPools>(player));

        var used = zone.Events<ItemUsedEvent>();
        Assert.Equal(1, used.Length);
        Assert.Equal(1, used[0].Slot);
    }

    /// <summary>An equipment binding routes to an unequip in the same tick.</summary>
    [Fact]
    public void Equipment_binding_routes_an_unequip_in_the_same_tick()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            equipment: EquipmentState.Empty.With(
                EquipmentSlot.Weapon,
                new ItemStack(InventoryTestKit.Sword, 1)));

        Assert.True(HotbarSystem.TryAssign(
            zone.World,
            player,
            3,
            InventoryTestKit.Sword,
            SlotType.Equipment,
            out _));

        zone.AddCommand(new PlayerCommand<UseHotbar>(player, 1, new UseHotbar(3)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.True(zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon).IsEmpty);
        Assert.Equal(
            new ItemStack(InventoryTestKit.Sword, 1),
            zone.World.Read<InventoryState>(player).GetSlot(0));
        Assert.Equal(1, zone.Events<ItemUnequippedEvent>().Length);
    }

    /// <summary>An empty binding is rejected without touching the inventory.</summary>
    [Fact]
    public void Empty_binding_is_rejected()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        zone.AddCommand(new PlayerCommand<UseHotbar>(player, 1, new UseHotbar(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A binding whose item left the inventory is rejected.</summary>
    [Fact]
    public void Binding_without_the_item_is_rejected()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        Assert.True(HotbarSystem.TryAssign(
            zone.World,
            player,
            0,
            InventoryTestKit.Elixir,
            SlotType.Inventory,
            out _));

        using (var write = zone.World.Write<InventoryState>(player))
        {
            write.Value = InventoryState.Empty;
        }

        zone.AddCommand(new PlayerCommand<UseHotbar>(player, 1, new UseHotbar(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
    }

    /// <summary>A hotbar binding cannot target the hotbar itself.</summary>
    [Fact]
    public void Assign_rejects_the_hotbar_slot_type()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        Assert.False(HotbarSystem.TryAssign(
            zone.World,
            player,
            0,
            InventoryTestKit.Elixir,
            SlotType.Hotbar,
            out _));
        Assert.True(zone.World.Read<HotbarState>(player).Get(0).IsEmpty);
    }

    /// <summary>A binding requires actual ownership of the item.</summary>
    [Fact]
    public void Assign_requires_ownership()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1));

        Assert.False(HotbarSystem.TryAssign(
            zone.World,
            player,
            0,
            InventoryTestKit.Elixir,
            SlotType.Inventory,
            out _));
        Assert.True(zone.World.Read<HotbarState>(player).Get(0).IsEmpty);
    }

    /// <summary>An out-of-range position is rejected with a structured reason.</summary>
    [Fact]
    public void Assign_rejects_an_out_of_range_position()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        Assert.False(HotbarSystem.TryAssign(
            zone.World,
            player,
            HotbarState.Capacity,
            InventoryTestKit.Elixir,
            SlotType.Inventory,
            out var reason));
        Assert.Equal(CommandRejectionReason.OutOfRange, reason);
    }

    /// <summary>Unassign clears the binding.</summary>
    [Fact]
    public void Unassign_clears_the_binding()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        Assert.True(HotbarSystem.TryAssign(
            zone.World,
            player,
            2,
            InventoryTestKit.Elixir,
            SlotType.Inventory,
            out _));
        Assert.True(HotbarSystem.TryUnassign(zone.World, player, 2, out _));
        Assert.True(zone.World.Read<HotbarState>(player).Get(2).IsEmpty);
    }

    /// <summary>Unassign by a dead actor returns false and leaves the binding and revision untouched.</summary>
    [Fact]
    public void Unassign_by_a_dead_actor_changes_nothing()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 0,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        using (var write = zone.World.Write<HotbarState>(player))
        {
            write.Value = HotbarState.Empty.With(2, new HotbarSlot(InventoryTestKit.Elixir, SlotType.Inventory));
        }

        var before = zone.World.Read<HotbarState>(player);
        var revision = zone.World.Revision;

        Assert.False(HotbarSystem.TryUnassign(zone.World, player, 2, out var reason));

        Assert.Equal(CommandRejectionReason.InvalidState, reason);
        Assert.Equal(before, zone.World.Read<HotbarState>(player));
        Assert.Equal(revision, zone.World.Revision);
    }

    /// <summary>A reserved inventory slot rejects the routed use.</summary>
    [Fact]
    public void Reserved_inventory_binding_is_rejected_downstream()
    {
        var zone = Zone(new StubReservations(0));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        Assert.True(HotbarSystem.TryAssign(
            zone.World,
            player,
            0,
            InventoryTestKit.Elixir,
            SlotType.Inventory,
            out _));

        zone.AddCommand(new PlayerCommand<UseHotbar>(player, 1, new UseHotbar(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.ReservationConflict);
        Assert.Equal(1, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A dead actor cannot trigger a binding.</summary>
    [Fact]
    public void Dead_actor_cannot_use_a_binding()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 0,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1)));

        zone.AddCommand(new PlayerCommand<UseHotbar>(player, 1, new UseHotbar(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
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
