using CryBits.Client.Inventory;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Shops;

namespace CryBits.Client.Shops;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class ShopsClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState(context => new ClientShopSession(context))
            .HandleEvent<ShopOpenedEvent>(
                static (opened, events) =>
                    events.Publish(
                        ShopOpenedRaised.Create((ulong)opened.Tick.Value, events.KeyOf(opened.Entity), opened.Shop)
                    )
            )
            .HandleEvent<ShopClosedEvent>(
                static (closed, events) =>
                    events.Publish(ShopClosedRaised.Create((ulong)closed.Tick.Value, events.KeyOf(closed.Entity)))
            )
            .HandleEvent<ShopPurchaseEvent>(
                static (sale, events) =>
                    events.Publish(
                        ShopRaised.Create(
                            (ulong)sale.Tick.Value,
                            events.KeyOf(sale.Entity),
                            sale.Item,
                            sale.Amount,
                            sale.TotalPrice,
                            bought: true
                        )
                    )
            )
            .HandleEvent<ShopSaleEvent>(
                static (sale, events) =>
                    events.Publish(
                        ShopRaised.Create(
                            (ulong)sale.Tick.Value,
                            events.KeyOf(sale.Entity),
                            sale.Item,
                            sale.Amount,
                            sale.TotalPrice,
                            bought: false
                        )
                    )
            )
            .HandleClientEvent<ShopOpenedRaised>(
                (opened, context) =>
                {
                    context.State<ClientShopSession>().Read(opened);
                    if (opened.Subject == context.Player.Key)
                    {
                        context.Window<InventoryWindow>().OpenBeside();
                    }
                }
            )
            .HandleClientEvent<ShopClosedRaised>((closed, context) => context.State<ClientShopSession>().Read(closed));
}
