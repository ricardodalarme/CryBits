using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Server.History;
using CryBits.Core.History;
using CryBits.Core.Math;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Server.Tests.Systems.Inventory;

namespace CryBits.Gameplay.Server.Tests.Domain.History;

/// <summary>Covers the item and money history facts the simulation systems report on the tick.</summary>
public sealed class ItemHistoryTests
{
    [Fact]
    public void A_shop_purchase_reports_money_destroyed_and_the_item_created()
    {
        var history = new RecordingItemHistoryJournal();
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent(), history: history);
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Gold, 50)),
            session: new ShopSession(InventoryTestKit.Market, Open: true));

        zone.AddCommand(new PlayerCommand<BuyItem>(player, 1, new BuyItem(InventoryTestKit.Market, InventoryTestKit.Elixir, 2)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        var key = zone.World.Entities.Key(player);
        Assert.Contains(
            history.Facts,
            fact => fact.Character.Equals(key)
                && fact.Reason == ItemHistoryReason.Shop
                && fact.Kind == ItemHistoryKind.Destroyed
                && fact.Item.Equals(InventoryTestKit.Gold)
                && fact.IsMoney
                && fact.Amount == 20
                && fact.Before == 50
                && fact.After == 30);
        Assert.Contains(
            history.Facts,
            fact => fact.Character.Equals(key)
                && fact.Reason == ItemHistoryReason.Shop
                && fact.Kind == ItemHistoryKind.Created
                && fact.Item.Equals(InventoryTestKit.Elixir)
                && !fact.IsMoney
                && fact.Amount == 2
                && fact.Before == 0
                && fact.After == 2);
    }

    [Fact]
    public void A_trade_reports_both_sides_moved_with_the_other_side_and_reference()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var a = zone.AddPlayer(1, inventoryA);
        var b = zone.AddPlayer(2, inventoryB);

        zone.AddCommand(new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(a, 2, new OfferTrade(b, 0, 10)));
        zone.AddCommand(new PlayerCommand<OfferTrade>(b, 3, new OfferTrade(a, 0, 1)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(a, 4, new ConfirmTrade(b, -1)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(b, 5, new ConfirmTrade(a, -1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var keyA = zone.World.Entities.Key(a);
        var keyB = zone.World.Entities.Key(b);
        Assert.True(zone.Trade.TryGetSession(keyA, out var session));
        Assert.All(
            zone.History.Facts.Where(fact => fact.Reason == ItemHistoryReason.Trade),
            fact => Assert.Equal(session.Id.Value, fact.Reference));

        Assert.Contains(
            zone.History.Facts,
            fact => fact.Character.Equals(keyA)
                && fact.Other.Equals(keyB)
                && fact.Item.Equals(InventoryTestKit.Gold)
                && fact.Kind == ItemHistoryKind.Moved
                && fact.IsMoney
                && fact.Before == 10
                && fact.After == 0
                && fact.Amount == 10);
        Assert.Contains(
            zone.History.Facts,
            fact => fact.Character.Equals(keyB)
                && fact.Other.Equals(keyA)
                && fact.Item.Equals(InventoryTestKit.Sword)
                && fact.Kind == ItemHistoryKind.Moved
                && !fact.IsMoney
                && fact.Before == 1
                && fact.After == 0);
        Assert.Contains(
            zone.History.Facts,
            fact => fact.Character.Equals(keyB)
                && fact.Other.Equals(keyA)
                && fact.Item.Equals(InventoryTestKit.Gold)
                && fact.After == 10
                && fact.Amount == 10);
    }

    [Fact]
    public void A_drop_and_a_pickup_report_the_move_and_the_other_side()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var dropper = zone.AddPlayer(1, DomainTestKit.Inventory((InventoryTestKit.Sword, 1)));
        var picker = zone.AddPlayer(2);

        zone.AddCommand(new PlayerCommand<DropItem>(dropper, 1, new DropItem(0, 1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        var ground = Assert.Single(zone.Events<ItemDroppedEvent>().ToArray()).GroundItem;
        var groundKey = zone.World.Entities.Key(ground);

        zone.AddCommand(new PlayerCommand<PickUpItem>(picker, 2, new PickUpItem(ground)));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        var dropperKey = zone.World.Entities.Key(dropper);
        var pickerKey = zone.World.Entities.Key(picker);
        Assert.Contains(
            zone.History.Facts,
            fact => fact.Character.Equals(dropperKey)
                && fact.Reason == ItemHistoryReason.Drop
                && fact.Kind == ItemHistoryKind.Moved
                && fact.GroundKey.Equals(groundKey)
                && fact.Before == 1
                && fact.After == 0);
        Assert.Contains(
            zone.History.Facts,
            fact => fact.Character.Equals(pickerKey)
                && fact.Reason == ItemHistoryReason.Pickup
                && fact.Kind == ItemHistoryKind.Moved
                && fact.Other.Equals(dropperKey)
                && fact.GroundKey.Equals(groundKey)
                && fact.Before == 0
                && fact.After == 1);
    }
}

/// <summary>A test journal that keeps every fact the systems report.</summary>
internal sealed class RecordingItemHistoryJournal : IItemHistoryJournal
{
    public List<ItemHistoryFact> Facts { get; } = [];

    public bool TryRecord(in ItemHistoryFact fact)
    {
        Facts.Add(fact);
        return true;
    }
}
