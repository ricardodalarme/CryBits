using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Persistence.Records;

/// <summary>
/// One durable content-defined equipment slot of a character.
/// </summary>
/// <remarks>
/// The slot is stored by its stable key and copy index, never by a runtime index, so removing or
/// reordering content cannot attach the item to another slot. The built-in slots keep their own enum
/// entries in <see cref="CharacterState.Equipment"/>.
/// </remarks>
/// <param name="SlotKey">The stable slot key, such as <c>ring</c>.</param>
/// <param name="Copy">The zero-based copy index when the slot definition has several copies.</param>
/// <param name="Item">The equipped item identity.</param>
public sealed record CustomEquipmentSlotState(string SlotKey, int Copy, ContentId<ItemDefinition> Item)
{
    /// <summary>The stable slot key, never blank.</summary>
    /// <exception cref="ArgumentException">The value is empty or whitespace.</exception>
    public string SlotKey { get; init; } =
        string.IsNullOrWhiteSpace(SlotKey)
            ? throw new ArgumentException("A durable custom equipment slot needs a key.", nameof(SlotKey))
            : SlotKey;

    /// <summary>The zero-based copy index, never negative.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int Copy { get; init; } =
        Copy < 0
            ? throw new ArgumentOutOfRangeException(nameof(Copy), Copy, "A slot copy index must not be negative.")
            : Copy;

    /// <summary>Returns <see langword="true"/> when nothing is equipped in the slot.</summary>
    public bool IsEmpty => Item.IsEmpty;
}
