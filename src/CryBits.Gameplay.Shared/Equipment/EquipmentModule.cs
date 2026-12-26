using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class EquipmentModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game
            .AddCommand<EquipItem>()
            .AddCommand<UnequipItem>()
            .AddEvent<ItemEquippedEvent>()
            .AddEvent<ItemUnequippedEvent>();
    }
}
