using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Shops;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class ShopsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<ShopSession>()
            .AddCommand<BuyItem>()
            .AddCommand<SellItem>()
            .AddEvent<ShopOpenedEvent>()
            .AddEvent<ShopClosedEvent>()
            .AddEvent<ShopPurchaseEvent>()
            .AddEvent<ShopSaleEvent>()
            .AddRefusal(CommandRejectionReason.ShopClosed, "The shop is closed at this hour.");
    }
}
