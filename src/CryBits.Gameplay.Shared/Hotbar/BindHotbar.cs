using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Shared.Hotbar;

/// <summary>Bind an inventory item to the hotbar; slot -1 clears.</summary>
/// <param name="HotbarSlot">The hotbar slot.</param>
/// <param name="InventorySlot">The inventory slot.</param>
[Command("rpg.bind_hotbar")]
public readonly partial record struct BindHotbar(int HotbarSlot, int InventorySlot) : ICheckedCommand
{
    /// <summary>The inventory slot value that clears the position.</summary>
    public const int Clear = -1;

    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Slot(HotbarSlot, HotbarState.Capacity, nameof(HotbarSlot));
        if (InventorySlot != Clear)
        {
            CommandGuard.Slot(InventorySlot, InventoryState.Capacity, nameof(InventorySlot));
        }
    }
}
