using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// A bounded stack of one item.
/// </summary>
/// <remarks>
/// The stack is the unit stored in inventory, equipment, and hotbar slots. An empty stack is
/// <see cref="Empty"/>, which holds no item and no amount; the slot collections use it instead of a
/// nullable reference or a sentinel identity.
/// </remarks>
/// <param name="Item">The item definition the stack holds.</param>
/// <param name="Amount">The number of items in the stack; a non-positive amount means no items.</param>
public readonly record struct ItemStack(ContentId<ItemDefinition> Item, int Amount)
{
    /// <summary>The empty stack, which holds no item.</summary>
    public static ItemStack Empty => default;

    /// <summary>Gets a value indicating whether this stack holds no item or no positive amount.</summary>
    public bool IsEmpty => Item.IsEmpty || Amount <= 0;
}
