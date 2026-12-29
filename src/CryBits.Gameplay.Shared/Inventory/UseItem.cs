using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Inventory;

/// <summary>Use an inventory slot.</summary>
/// <param name="InventorySlot">The inventory slot.</param>
[Command("rpg.use_item")]
public readonly partial record struct UseItem(int InventorySlot) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Slot(InventorySlot, InventoryState.Capacity, nameof(InventorySlot));
    }
}
