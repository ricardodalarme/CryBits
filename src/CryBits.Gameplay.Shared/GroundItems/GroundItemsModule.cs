using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.GroundItems;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class GroundItemsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game
            .AddCommand<DropItem>()
            .AddCommand<PickUpItem>()
            .AddEvent<ItemDroppedEvent>()
            .AddEvent<ItemPickedUpEvent>();
    }
}
