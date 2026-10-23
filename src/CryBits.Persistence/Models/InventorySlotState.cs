using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Persistence.Models;

/// <summary>
/// One durable inventory slot of a character.
/// </summary>
/// <remarks>
/// Slots are stored sparsely: an array entry only exists for an occupied slot, and an entry with an
/// empty <see cref="Item"/> identity represents an explicitly empty slot. Slot indices are inside
/// <c>0..<see cref="Capacity"/>)</c> and never repeat inside one character document.
/// </remarks>
/// <param name="Slot">The zero-based inventory slot index.</param>
/// <param name="Item">The item occupying the slot, or <see cref="ContentId{T}.Empty"/> for an empty slot.</param>
/// <param name="Amount">The stack size. Zero exactly when the slot is empty.</param>
public readonly record struct InventorySlotState(
    int Slot,
    ContentId<ItemDefinition> Item,
    int Amount)
{
    /// <summary>The number of inventory slots a character has.</summary>
    public const int Capacity = 30;

    /// <summary>Returns <see langword="true"/> when the slot carries no item.</summary>
    public bool IsEmpty => Item.IsEmpty && Amount == 0;

    /// <summary>Returns <see langword="true"/> when the slot index, identity, and amount are consistent.</summary>
    public bool IsValid =>
        Slot >= 0
        && Slot < Capacity
        && (Item.IsEmpty ? Amount == 0 : Amount > 0);
}
