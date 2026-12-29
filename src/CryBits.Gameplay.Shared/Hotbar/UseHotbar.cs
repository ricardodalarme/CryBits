using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Hotbar;

/// <summary>Trigger a hotbar binding.</summary>
/// <param name="HotbarSlot">The hotbar slot.</param>
[Command("rpg.use_hotbar")]
public readonly partial record struct UseHotbar(int HotbarSlot) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Slot(HotbarSlot, HotbarState.Capacity, nameof(HotbarSlot));
    }
}
