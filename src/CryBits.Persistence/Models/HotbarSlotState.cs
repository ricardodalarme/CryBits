using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Persistence.Models;

/// <summary>
/// One durable hotbar binding of a character.
/// </summary>
/// <remarks>
/// A binding points at a content item; the hotbar never stores item amounts. An entry with an empty
/// <see cref="Item"/> identity is an unbound hotbar key.
/// </remarks>
/// <param name="Slot">The zero-based hotbar slot index.</param>
/// <param name="Item">The bound item, or <see cref="ContentId{T}.Empty"/> when the key is unbound.</param>
/// <param name="IsSpell">Whether <paramref name="Item"/> carries the identity of a known spell instead.</param>
public readonly record struct HotbarSlotState(
    int Slot,
    ContentId<ItemDefinition> Item,
    bool IsSpell = false)
{
    /// <summary>The number of hotbar slots a character has.</summary>
    public const int Capacity = 10;

    /// <summary>Returns <see langword="true"/> when the hotbar key is unbound.</summary>
    public bool IsEmpty => Item.IsEmpty;

    /// <summary>Returns <see langword="true"/> when the slot index is inside the hotbar.</summary>
    public bool IsValid => Slot >= 0 && Slot < Capacity;
}
