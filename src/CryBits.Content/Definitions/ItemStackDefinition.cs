using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// A reference to an item definition together with a stack size.
/// </summary>
/// <param name="Item">The referenced item definition.</param>
/// <param name="Amount">The number of items in the stack.</param>
public readonly record struct ItemStackDefinition(ContentId<ItemDefinition> Item, int Amount);
