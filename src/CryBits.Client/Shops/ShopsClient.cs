using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Shops;

namespace CryBits.Client.Shops;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class ShopsClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<ShopSession>(context => new ShopSession(context))
            .HandleEvent<ShopOpenedEvent>(
                static (opened, events) =>
                    events.Publish(
                        ClientEvent.ShopOpened((ulong)opened.Tick.Value, events.KeyOf(opened.Entity), opened.Shop)
                    )
            )
            .HandleEvent<ShopClosedEvent>(
                static (closed, events) =>
                    events.Publish(ClientEvent.ShopClosed((ulong)closed.Tick.Value, events.KeyOf(closed.Entity)))
            )
            .HandleEvent<ShopPurchaseEvent>(
                static (sale, events) =>
                    events.Publish(
                        ClientEvent.Shop(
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
                        ClientEvent.Shop(
                            (ulong)sale.Tick.Value,
                            events.KeyOf(sale.Entity),
                            sale.Item,
                            sale.Amount,
                            sale.TotalPrice,
                            bought: false
                        )
                    )
            );
}
