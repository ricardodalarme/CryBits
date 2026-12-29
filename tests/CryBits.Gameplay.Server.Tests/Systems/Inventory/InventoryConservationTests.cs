using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Systems.Inventory;

/// <summary>
/// Conservation and multi-slot coverage for the inventory domain: currency removal across stacks, item
/// removal across slots, event counts, and same-tick trade arithmetic.
/// </summary>
public sealed class InventoryConservationTests
{
    /// <summary>No sequence of moves, splits, swaps, and merges creates or destroys an item.</summary>
    [Fact]
    public void Random_item_moves_conserve_every_item()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory(
                (InventoryTestKit.Rock, 5),
                (InventoryTestKit.Rock, 3),
                (InventoryTestKit.Sword, 1),
                (InventoryTestKit.Elixir, 4)
            )
        );
        var expected = Totals(zone.World.Read<InventoryState>(player));
        var random = new Random(1234);

        for (var step = 1; step <= 2000; step++)
        {
            zone.AddCommand(
                new PlayerCommand<MoveItem>(
                    player,
                    (uint)step,
                    new MoveItem(random.Next(8), random.Next(8), random.Next(1, 8))
                )
            );
            zone.RunPhase(SystemPhase.Simulation, step);

            var inventory = zone.World.Read<InventoryState>(player);
            Assert.Equal(expected, Totals(inventory));
            foreach (var stack in inventory.Slots)
            {
                Assert.True(stack.IsEmpty || stack.Amount <= InventoryTestKit.RockMaxStack * 2);
            }
        }
    }

    private static string Totals(InventoryState inventory) =>
        string.Join(
            ",",
            inventory
                .Slots.ToArray()
                .Where(stack => !stack.IsEmpty)
                .GroupBy(stack => stack.Item)
                .Select(group => $"{group.Key}={group.Sum(stack => stack.Amount)}")
                .Order(StringComparer.Ordinal)
        );

    /// <summary>Currency is removed from several stacks in ascending slot order.</summary>
    [Fact]
    public void Buy_removes_currency_across_stacks()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory(
                (InventoryTestKit.Gold, 5),
                (InventoryTestKit.Rock, 1),
                (InventoryTestKit.Gold, 10)
            ),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(new ItemStack(InventoryTestKit.Elixir, 1), inventory.GetSlot(0));
        Assert.Equal(1, inventory.GetSlot(1).Amount);
        Assert.Equal(5, inventory.GetSlot(2).Amount);
        Assert.Equal(5, TotalItems(inventory, InventoryTestKit.Gold));
        Assert.Equal(1, TotalItems(inventory, InventoryTestKit.Rock));
    }

    /// <summary>A sale removes items from several stacks in ascending slot order.</summary>
    [Fact]
    public void Sell_removes_items_across_slots()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 2), (InventoryTestKit.Elixir, 3)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 4))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(new ItemStack(InventoryTestKit.Gold, 16), inventory.GetSlot(0));
        Assert.Equal(new ItemStack(InventoryTestKit.Elixir, 1), inventory.GetSlot(1));
        Assert.True(inventory.GetSlot(2).IsEmpty);
    }

    /// <summary>Equipping uses the definition's slot, never a client-supplied one.</summary>
    [Fact]
    public void Equip_uses_the_definition_slot()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Plate, 1))
        );

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var equipment = zone.World.Read<EquipmentState>(player);
        Assert.Equal(new ItemStack(InventoryTestKit.Plate, 1), equipment.Get(EquipmentSlot.Armor));
        Assert.True(equipment.Get(EquipmentSlot.Weapon).IsEmpty);
    }

    /// <summary>Two purchases in one tick emit one event each, in command order.</summary>
    [Fact]
    public void Two_purchases_emit_one_event_each_in_order()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 50)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 2, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Rock, 2))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var purchases = zone.Events<ShopPurchaseEvent>();
        Assert.Equal(2, purchases.Length);
        Assert.Equal(InventoryTestKit.Elixir, purchases[0].Item);
        Assert.Equal(10, purchases[0].TotalPrice);
        Assert.Equal(InventoryTestKit.Rock, purchases[1].Item);
        Assert.Equal(10, purchases[1].TotalPrice);
        Assert.Equal(30, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A buy and a sell in one tick settle in the fixed buy-then-sell order and conserve value.</summary>
    [Fact]
    public void Buy_then_sell_in_one_tick_conserves_the_arithmetic()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 50), (InventoryTestKit.Rock, 1)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 2))
        );
        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 2, new SellItem(InventoryTestKit.Market, InventoryTestKit.Rock, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);

        // Bought 2 elixir for 20 and sold 1 rock for 1: every unit and coin is accounted for.
        Assert.Equal(50 - 20 + 1, TotalItems(inventory, InventoryTestKit.Gold));
        Assert.Equal(2, TotalItems(inventory, InventoryTestKit.Elixir));
        Assert.Equal(0, TotalItems(inventory, InventoryTestKit.Rock));

        var purchases = zone.Events<ShopPurchaseEvent>();
        Assert.Equal(1, purchases.Length);
        Assert.Equal(20, purchases[0].TotalPrice);

        var sales = zone.Events<ShopSaleEvent>();
        Assert.Equal(1, sales.Length);
        Assert.Equal(1, sales[0].TotalPrice);

        Assert.Equal(0, zone.Events<CommandRejectedEvent>().Length);
    }

    /// <summary>A successful operation emits no rejection; a rejected one emits no success fact.</summary>
    [Fact]
    public void Success_and_rejection_events_are_exclusive()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 50)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(1, zone.Events<ShopPurchaseEvent>().Length);
        Assert.Equal(0, zone.Events<CommandRejectedEvent>().Length);

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 2, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 99))
        );
        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Equal(0, zone.Events<ShopPurchaseEvent>().Length);
        Assert.Equal(1, zone.Events<CommandRejectedEvent>().Length);
    }

    /// <summary>An item is never lost or duplicated by a rejected equip.</summary>
    [Fact]
    public void Rejected_equip_conserves_the_total_item_count()
    {
        var inventory = InventoryTestKit.Full(InventoryTestKit.Plate);
        inventory = inventory.WithSlot(0, new ItemStack(InventoryTestKit.Sword, 2));
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            equipment: EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(InventoryTestKit.MageStaff, 1))
        );

        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(2, TotalItems(zone.World.Read<InventoryState>(player), InventoryTestKit.Sword));
    }

    /// <summary>Builds a zone with the standard fixture content.</summary>
    private static InventoryZone Zone() => InventoryTestKit.NewZone(InventoryTestKit.NewContent());

    /// <summary>Sums every stack of one item across the inventory.</summary>
    private static int TotalItems(in InventoryState inventory, ContentId<ItemDefinition> item)
    {
        var total = 0;
        var slots = inventory.Slots;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty && slots[index].Item.Equals(item))
            {
                total += slots[index].Amount;
            }
        }

        return total;
    }
}
