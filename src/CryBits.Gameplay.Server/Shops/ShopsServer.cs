using CryBits.Gameplay.Shared.Shops;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Shops;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class ShopsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent(
                static (in ShopOpenedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in ShopClosedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(static (in ShopPurchaseEvent f, IEventViewer viewer) => viewer.Sees(f.Entity))
            .SendEvent(static (in ShopSaleEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }
}
