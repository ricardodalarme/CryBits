using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>The shared part of this feature: the components, commands and events that cross the network.</summary>
public sealed class EquipmentModule : IGameModule
{
    private const ushort EquipmentNumber = 6;

    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<EquipmentState>("rpg.equipment", EquipmentNumber)
            .AddCommand<EquipItem>()
            .AddCommand<UnequipItem>()
            .AddEvent<ItemEquippedEvent>()
            .AddEvent<ItemUnequippedEvent>();
    }
}
