using CryBits.Gameplay.Shared.Inventory;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>Equip the item of a slot.</summary>
/// <param name="InventorySlot">The inventory slot.</param>
[Command("rpg.equip")]
public readonly partial record struct EquipItem(int InventorySlot) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Slot(InventorySlot, InventoryState.Capacity, nameof(InventorySlot));
    }
}
