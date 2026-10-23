using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Persistence.Models;

/// <summary>
/// One durable equipment slot of a character.
/// </summary>
/// <remarks>
/// An entry with an empty <see cref="Item"/> identity is an unequipped slot. Each
/// <see cref="Content.Definitions.EquipmentSlot"/> appears at most once per character document.
/// </remarks>
/// <param name="Slot">The exclusive equipment slot.</param>
/// <param name="Item">The equipped item, or <see cref="ContentId{T}.Empty"/> when nothing is equipped.</param>
public readonly record struct EquipmentSlotState(
    EquipmentSlot Slot,
    ContentId<ItemDefinition> Item)
{
    /// <summary>The number of exclusive equipment slots.</summary>
    public const int Capacity = 6;

    /// <summary>Returns <see langword="true"/> when nothing is equipped in the slot.</summary>
    public bool IsEmpty => Item.IsEmpty;

    /// <summary>Returns <see langword="true"/> when the slot names a defined equipment position.</summary>
    public bool IsValid => Slot is >= EquipmentSlot.Weapon and <= EquipmentSlot.Accessory;
}
