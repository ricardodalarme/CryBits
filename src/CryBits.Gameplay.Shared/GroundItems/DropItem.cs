using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Shared.GroundItems;

/// <summary>Drop from a slot.</summary>
/// <param name="InventorySlot">The inventory slot.</param>
/// <param name="Amount">The amount.</param>
[Command("rpg.drop_item")]
public readonly partial record struct DropItem(int InventorySlot, int Amount) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Slot(InventorySlot, InventoryState.Capacity, nameof(InventorySlot));
        CommandGuard.Amount(Amount, nameof(Amount));
    }
}
