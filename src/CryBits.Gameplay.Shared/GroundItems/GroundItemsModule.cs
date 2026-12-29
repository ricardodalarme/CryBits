using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;

namespace CryBits.Gameplay.Shared.GroundItems;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class GroundItemsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<GroundItem>()
            .AddCommand<DropItem>()
            .AddCommand<PickUpItem>()
            .AddEvent<ItemDroppedEvent>()
            .AddEvent<ItemPickedUpEvent>()
            .AddRefusal(CommandRejectionReason.NotYourLoot, "That is not yours yet.");
        game.AddEntityKind<GroundItem>(EntityKind.GroundItem, typeof(Position));
    }
}
