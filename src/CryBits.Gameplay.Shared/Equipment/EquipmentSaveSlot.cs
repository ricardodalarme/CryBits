using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>
/// One content-defined equipment slot as a character snapshot carries it for saving.
/// </summary>
/// <remarks>
/// The slot is stored by its stable key and copy index, never by its runtime slot index, so a content
/// reorder cannot attach a saved ring to another slot (ADR-071).
/// </remarks>
/// <param name="SlotKey">The stable slot key, such as <c>ring</c>.</param>
/// <param name="Copy">The zero-based copy index when the slot definition has several copies.</param>
/// <param name="Item">The equipped item identity.</param>
public sealed record EquipmentSaveSlot(string SlotKey, int Copy, ContentId<ItemDefinition> Item)
{
    /// <summary>The stable slot key, never blank.</summary>
    /// <exception cref="ArgumentException">The value is empty or whitespace.</exception>
    public string SlotKey { get; init; } =
        string.IsNullOrWhiteSpace(SlotKey)
            ? throw new ArgumentException("A saved equipment slot needs a key.", nameof(SlotKey))
            : SlotKey;

    /// <summary>The zero-based copy index, never negative.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int Copy { get; init; } =
        Copy < 0
            ? throw new ArgumentOutOfRangeException(nameof(Copy), Copy, "A slot copy index must not be negative.")
            : Copy;
}
