using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Inventory;

/// <summary>Move units between inventory slots.</summary>
/// <param name="FromSlot">The from slot.</param>
/// <param name="ToSlot">The to slot.</param>
/// <param name="Amount">The amount.</param>
[Command("rpg.move_item")]
public readonly partial record struct MoveItem(int FromSlot, int ToSlot, int Amount) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Slot(FromSlot, InventoryState.Capacity, nameof(FromSlot));
        CommandGuard.Slot(ToSlot, InventoryState.Capacity, nameof(ToSlot));
        CommandGuard.Amount(Amount, nameof(Amount));
    }
}
