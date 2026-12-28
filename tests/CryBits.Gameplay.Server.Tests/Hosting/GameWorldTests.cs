using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Tests.Domain;
using CryBits.Gameplay.Server.Tests.Systems.Core;
using CryBits.Gameplay.Server.Tests.Systems.Inventory;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Simulation.Game;

namespace CryBits.Gameplay.Server.Tests.Hosting;

/// <summary>A game world run without the server: commit, refusal and cancelled tick.</summary>
public sealed class GameWorldTests
{
    private static readonly ZoneId Zone = CoreSystemTestKit.Zone;

    private sealed record Trade(GameWorld Game, TestLedger Ledger, TestLayout Layout, EntityHandle A, EntityHandle B)
    {
        internal IReadOnlyList<(ZoneId Zone, ZoneFault Fault)> Step(long tick) =>
            Game.Step(new Tick(tick), Layout.Content, Ledger);

        internal (int A, int B) Bags()
        {
            Assert.True(Game.TryGet(Zone, out var plan));
            var world = plan.Zone.World;
            return (world.Read<InventoryState>(A).GetSlot(0).Amount, world.Read<InventoryState>(B).GetSlot(0).Amount);
        }

        internal T[] Events<T>()
            where T : struct
        {
            Assert.True(Game.TryGet(Zone, out var plan));
            return plan.EventBatch!.Read<T>().ToArray();
        }
    }

    // Two players with an offer on the table; the next tick confirms it.
    private static Trade Offered()
    {
        var content = DomainTestKit.Content();
        var ledger = new TestLedger();
        var layout = new TestLayout(content, ledger, Zone);
        var game = new GameWorld(layout, GameWorldTestKit.Rate, captures: batch =>
        {
            batch.Register<TradeCommittedEvent>();
            batch.Register<TradeUpdatedEvent>();
        });
        Assert.True(game.Build(content));
        Assert.True(game.TryGet(Zone, out var plan));
        var a = GameWorldTestKit.AddPlayer(
            plan.Zone,
            1,
            DomainTestKit.Map,
            new TilePosition(2, 1),
            DomainTestKit.Inventory((InventoryTestKit.Gold, 10))
        );
        var b = GameWorldTestKit.AddPlayer(
            plan.Zone,
            2,
            DomainTestKit.Map,
            new TilePosition(3, 1),
            DomainTestKit.Inventory((InventoryTestKit.Sword, 1))
        );
        var trade = new Trade(game, ledger, layout, a, b);
        game.Submit(Zone, new PlayerCommand<InviteToTrade>(a, 1, new InviteToTrade(b)));
        game.Submit(Zone, new PlayerCommand<OfferTrade>(a, 2, new OfferTrade(b, 0, 10)));
        game.Submit(Zone, new PlayerCommand<OfferTrade>(b, 3, new OfferTrade(a, 0, 1)));
        Assert.Empty(trade.Step(1));
        game.Submit(Zone, new PlayerCommand<ConfirmTrade>(a, 4, new ConfirmTrade(b, -1)));
        game.Submit(Zone, new PlayerCommand<ConfirmTrade>(b, 5, new ConfirmTrade(a, -1)));
        return trade;
    }

    [Fact]
    public void A_confirmed_trade_moves_the_items_and_reaches_the_durable_side()
    {
        var trade = Offered();

        Assert.Empty(trade.Step(2));

        Assert.Equal((1, 10), trade.Bags());
        Assert.Single(trade.Ledger.Durable);
        Assert.Single(trade.Events<TradeCommittedEvent>());
    }

    [Fact]
    public void A_refused_journal_record_moves_nothing()
    {
        var trade = Offered();
        trade.Ledger.Refuse = true;

        Assert.Empty(trade.Step(2));

        Assert.Equal((10, 1), trade.Bags());
        Assert.Empty(trade.Ledger.Durable);
        Assert.Empty(trade.Events<TradeCommittedEvent>());
    }

    [Fact]
    public void A_cancelled_tick_stores_nothing_and_the_zone_starts_again_from_content()
    {
        var trade = Offered();
        trade.Ledger.FailPrepare = true;
        Assert.True(trade.Game.TryGet(Zone, out var before));

        var faulted = Assert.Single(trade.Step(2));

        Assert.Equal((Zone, false), (faulted.Zone, faulted.Fault.Committed));
        Assert.Equal("refused at preflight", faulted.Fault.Exception.Message);
        Assert.Empty(trade.Ledger.Staged);
        Assert.Empty(trade.Ledger.Durable);
        Assert.True(trade.Game.TryGet(Zone, out var after));
        Assert.NotSame(before.Zone, after.Zone);
        Assert.Equal(0, after.Zone.World.Entities.AliveCount);
    }

    [Fact]
    public void A_cancelled_tick_leaves_no_party_behind()
    {
        var trade = Offered();
        var parties = trade.Layout.Parties;
        var (leader, member) = (DomainTestKit.Key(1), DomainTestKit.Key(2));
        Assert.True(parties.TryInvite(new Tick(1), leader, member, out _));
        parties.ClearPendingChanges();
        trade.Ledger.FailPrepare = true;
        trade.Game.Submit(Zone, new PlayerCommand<AcceptParty>(trade.B, 6, new AcceptParty(trade.A)));

        Assert.Single(trade.Game.Step(new Tick(2), trade.Layout.Content, trade.Ledger, [parties]));

        Assert.False(parties.TryGetParty(member, out _));
        Assert.Equal(0, parties.PendingChangeCount);
        Assert.True(parties.TryAccept(new Tick(3), leader, member, out _));
    }

    [Fact]
    public void One_zone_that_cannot_be_built_does_not_take_the_others_with_it()
    {
        var content = DomainTestKit.Content();
        var other = new ZoneId(Guid.Parse("22222222-2222-2222-2222-222222222222"));
        var layout = new TestLayout(content, new TestLedger(), Zone, other) { Broken = Zone };
        var game = new GameWorld(layout, GameWorldTestKit.Rate);

        Assert.Throws<AggregateException>(() => game.Build(content));

        Assert.Equal(other, Assert.Single(game.Zones).Zone.Id);
        Assert.False(game.Build(content));
    }

    [Fact]
    public void A_zone_that_keeps_failing_stays_closed()
    {
        var trade = Offered();
        trade.Ledger.FailPrepare = true;

        for (var tick = 2; tick < 2 + GameWorld.MaxZoneFaults; tick++)
        {
            Assert.Single(trade.Step(tick));
        }

        Assert.Empty(trade.Game.Zones);
    }
}
