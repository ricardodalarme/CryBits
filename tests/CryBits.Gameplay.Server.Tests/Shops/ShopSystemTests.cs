using CryBits.Content.Definitions.Shops;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Shops;

/// <summary>
/// Coverage of the shop system: opening, buying, selling, conservation, and session lifecycle.
/// </summary>
public sealed class ShopSystemTests
{
    /// <summary>An NPC whose definition names a shop opens that shop when the actor is adjacent.</summary>
    [Fact]
    public void Open_through_an_npc_that_names_a_shop()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.Merchant);

        Assert.True(ShopSystem.TryOpen(zone.World, zone.Content, player, npc, out var reason));
        Assert.Equal(CommandRejectionReason.InvalidState, reason);

        var session = zone.World.Read<ShopSession>(player);
        Assert.True(session.IsOpen);
        Assert.Equal(InventoryTestKit.Market, session.Shop);
    }

    /// <summary>A shop refuses outside its hours, and says why.</summary>
    [Fact]
    public void Open_refuses_a_closed_shop()
    {
        var content = InventoryTestKit.NewContent(
            rules: InventoryTestKit.Rules() with
            {
                Clock = new(dayMinutes: 24),
            },
            shopHours: (8, 19)
        );
        var zone = InventoryTestKit.NewZone(content, null);
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.Merchant);

        Assert.False(ShopSystem.TryOpen(zone.World, content, player, npc, out var reason, hour: 20));
        Assert.Equal(CommandRejectionReason.ShopClosed, reason);
        Assert.True(ShopSystem.TryOpen(zone.World, content, player, npc, out _, hour: 8));
    }

    /// <summary>An NPC outside interaction range cannot be used to open its shop.</summary>
    [Fact]
    public void Open_rejects_an_out_of_range_npc()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(4, 4), InventoryTestKit.Merchant);

        Assert.False(ShopSystem.TryOpen(zone.World, zone.Content, player, npc, out var reason));
        Assert.Equal(CommandRejectionReason.OutOfRangeTarget, reason);
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
    }

    /// <summary>An NPC without a shop cannot open one.</summary>
    [Fact]
    public void Open_rejects_an_npc_without_a_shop()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.PlainNpc);

        Assert.False(ShopSystem.TryOpen(zone.World, zone.Content, player, npc, out _));
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
    }

    /// <summary>Talking to a keeper opens the shop, and walking away closes it.</summary>
    [Fact]
    public void Interact_opens_the_shop_and_walking_away_closes_it()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var npc = zone.AddNpc(2, new TilePosition(2, 1), InventoryTestKit.Merchant);

        zone.AddCommand(new PlayerCommand<Interact>(player, 1, new Interact(npc)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(InventoryTestKit.Market, Assert.Single(zone.Events<ShopOpenedEvent>().ToArray()).Shop);

        using (var write = zone.World.Write<Position>(player))
        {
            write.Value = write.Value with { World = new TilePosition(7, 7).ToWorldCenter() };
        }

        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
        Assert.Equal(player, Assert.Single(zone.Events<ShopClosedEvent>().ToArray()).Entity);
    }

    /// <summary>A keeper too far away, or a target that keeps no shop, is refused with a reason.</summary>
    [Fact]
    public void Interact_refuses_a_far_or_wrong_target()
    {
        var zone = Zone();
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var far = zone.AddNpc(2, new TilePosition(6, 6), InventoryTestKit.Merchant);
        var plain = zone.AddNpc(3, new TilePosition(2, 1), InventoryTestKit.PlainNpc);

        zone.AddCommand(new PlayerCommand<Interact>(player, 1, new Interact(far)));
        zone.RunPhase(SystemPhase.Simulation, 1);
        AssertRejected(zone, CommandRejectionReason.OutOfRangeTarget);

        zone.AddCommand(new PlayerCommand<Interact>(player, 2, new Interact(plain)));
        zone.RunPhase(SystemPhase.Simulation, 2);
        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
    }

    /// <summary>A purchase removes currency and adds the item in the same tick.</summary>
    [Fact]
    public void Buy_commits_currency_and_item_in_the_same_tick()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 50)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 2))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(30, inventory.GetSlot(0).Amount);
        Assert.Equal(new ItemStack(InventoryTestKit.Elixir, 2), inventory.GetSlot(1));

        var purchases = zone.Events<ShopPurchaseEvent>();
        Assert.Equal(1, purchases.Length);
        Assert.Equal(InventoryTestKit.Elixir, purchases[0].Item);
        Assert.Equal(2, purchases[0].Amount);
        Assert.Equal(20, purchases[0].TotalPrice);
    }

    /// <summary>A purchase splits across slots at the authored stack cap.</summary>
    [Fact]
    public void Buy_splits_at_the_maximum_stack()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 50)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Rock, 7))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(15, inventory.GetSlot(0).Amount);
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, InventoryTestKit.RockMaxStack), inventory.GetSlot(1));
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 2), inventory.GetSlot(2));
    }

    /// <summary>Stacking into an existing stack spends only the missing room in a new slot.</summary>
    [Fact]
    public void Buy_stacks_into_an_existing_stack_before_a_new_slot()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 20), (InventoryTestKit.Rock, 4)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Rock, 3))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(5, inventory.GetSlot(0).Amount);
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 5), inventory.GetSlot(1));
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 2), inventory.GetSlot(2));
    }

    /// <summary>Insufficient currency rejects the purchase and conserves everything.</summary>
    [Fact]
    public void Buy_without_enough_currency_conserves_state()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Gold, 5));
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.NotEnoughCurrency);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(0, zone.Events<ShopPurchaseEvent>().Length);
    }

    /// <summary>A full inventory rejects the purchase and conserves everything.</summary>
    [Fact]
    public void Buy_with_a_full_inventory_conserves_state()
    {
        var inventory = InventoryTestKit
            .Full(InventoryTestKit.Plate)
            .WithSlot(0, new ItemStack(InventoryTestKit.Gold, 100));
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InventoryFull);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(0, zone.Events<ShopPurchaseEvent>().Length);
    }

    /// <summary>An item the shop does not offer is rejected.</summary>
    [Fact]
    public void Buy_rejects_an_item_the_shop_does_not_offer()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 100)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Plate, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(100, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A purchase against a closed session is rejected.</summary>
    [Fact]
    public void Buy_requires_an_open_session()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 100))
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(100, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A command for a shop other than the open one is rejected.</summary>
    [Fact]
    public void Buy_requires_the_open_shop_identity()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 100)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        var otherShop = new ContentId<ShopDefinition>(Guid.Parse("20000000-0000-4000-8000-000000000099"));
        zone.AddCommand(new PlayerCommand<BuyItem>(player, 1, new BuyItem(otherShop, InventoryTestKit.Elixir, 1)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(100, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A catalog without a currency item rejects the purchase instead of guessing.</summary>
    [Fact]
    public void Buy_without_a_currency_item_is_rejected()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent(withCurrency: false));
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

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(50, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A shop entry removed by content validation is rejected.</summary>
    [Fact]
    public void Buy_rejects_an_item_missing_from_the_shop_definition()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent(withShopItem: false));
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

        AssertRejected(zone, CommandRejectionReason.InvalidState);
    }

    /// <summary>A reserved currency slot blocks the purchase.</summary>
    [Fact]
    public void Buy_rejects_a_reserved_currency_slot()
    {
        var zone = Zone(new StubReservations(0));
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

        AssertRejected(zone, CommandRejectionReason.ReservationConflict);
        Assert.Equal(50, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A sale removes the item and pays the authored price in one tick.</summary>
    [Fact]
    public void Sell_commits_item_and_currency_in_the_same_tick()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 3)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 2))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        var inventory = zone.World.Read<InventoryState>(player);
        Assert.Equal(new ItemStack(InventoryTestKit.Elixir, 1), inventory.GetSlot(0));
        Assert.Equal(new ItemStack(InventoryTestKit.Gold, 8), inventory.GetSlot(1));

        var sales = zone.Events<ShopSaleEvent>();
        Assert.Equal(1, sales.Length);
        Assert.Equal(2, sales[0].Amount);
        Assert.Equal(8, sales[0].TotalPrice);
    }

    /// <summary>An item the shop does not buy is rejected.</summary>
    [Fact]
    public void Sell_rejects_an_item_the_shop_does_not_buy()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Plate, 1)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Plate, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(new ItemStack(InventoryTestKit.Plate, 1), zone.World.Read<InventoryState>(player).GetSlot(0));
    }

    /// <summary>Selling more than the entity owns is rejected and conserved.</summary>
    [Fact]
    public void Sell_more_than_owned_is_rejected()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Elixir, 1));
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 2))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
        Assert.Equal(0, zone.Events<ShopSaleEvent>().Length);
    }

    /// <summary>Selling the currency itself is rejected so a price cannot mint money.</summary>
    [Fact]
    public void Sell_rejects_the_currency_item()
    {
        var inventory = InventoryTestKit.Inventory((InventoryTestKit.Gold, 10));
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: inventory,
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Gold, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.True(inventory.Equals(zone.World.Read<InventoryState>(player)));
    }

    /// <summary>A reserved stack blocks the sale.</summary>
    [Fact]
    public void Sell_rejects_a_reserved_stack()
    {
        var zone = Zone(new StubReservations(0));
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Elixir, 2)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<SellItem>(player, 1, new SellItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.ReservationConflict);
        Assert.Equal(2, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A dead actor cannot trade, and its session is closed.</summary>
    [Fact]
    public void Dead_actor_cannot_buy()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            hp: 0,
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 50)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
        Assert.Equal(50, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    /// <summary>A zone transfer closes the shop session at the next simulation phase.</summary>
    [Fact]
    public void Zone_transfer_closes_the_session()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        zone.World.Add(
            player,
            new ZoneTransfer(
                new ZoneId(Guid.Parse("99999999-8888-4777-8666-555555555555")),
                CoreSystemTestKit.WarpMap,
                new TilePosition(5, 5),
                TransferState.Requested
            )
        );

        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);
        Assert.True(zone.World.Read<ShopSession>(player).Shop.IsEmpty);
    }

    /// <summary>Closing the session makes a later purchase fail without a transfer.</summary>
    [Fact]
    public void Close_clears_the_session()
    {
        var zone = Zone();
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 50)),
            session: new ShopSession(InventoryTestKit.Market, Open: true)
        );

        ShopSystem.Close(zone.World, player);
        Assert.False(zone.World.Read<ShopSession>(player).IsOpen);

        zone.AddCommand(
            new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 1))
        );
        zone.RunPhase(SystemPhase.Simulation, 1);

        AssertRejected(zone, CommandRejectionReason.InvalidState);
        Assert.Equal(50, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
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
