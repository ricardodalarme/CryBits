using CryBits.Contracts.Modules;
using CryBits.Contracts.Shops;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Shops;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class ShopsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<BuyItem, ShopBuyCommand>(static c =>
                new ShopBuyCommand(c.Actor, c.Sequence, c.Command.Shop, c.Command.Item, c.Command.Amount))
            .ReceiveCommand<SellItem, ShopSellCommand>(static c =>
                new ShopSellCommand(c.Actor, c.Sequence, c.Command.Shop, c.Command.Item, c.Command.Amount))
            .SendEvent<ShopOpenedEvent>(static (in ShopOpenedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity))
            .SendEvent<ShopClosedEvent>(static (in ShopClosedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity))
            .SendEvent<ShopPurchaseEvent>(static (in ShopPurchaseEvent f, IEventViewer viewer) => viewer.Sees(f.Entity))
            .SendEvent<ShopSaleEvent>(static (in ShopSaleEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }
}
