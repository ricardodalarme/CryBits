using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Inventory;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class InventoryModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game
            .AddCommand<UseItem>()
            .AddCommand<MoveItem>()
            .AddEvent<ItemUsedEvent>();
    }
}
