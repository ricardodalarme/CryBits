using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Inventory;

/// <summary>The shared part of this feature: the components, commands and events that cross the network.</summary>
public sealed class InventoryModule : IGameModule
{
    private const ushort InventoryNumber = 5;

    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<InventoryState>("rpg.inventory", InventoryNumber)
            .AddCommand<UseItem>()
            .AddCommand<MoveItem>()
            .AddEvent<ItemUsedEvent>();
    }
}
