using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Items;

/// <summary>
/// A reference to an item definition together with a stack size.
/// </summary>
/// <param name="Item">The referenced item definition.</param>
/// <param name="Amount">The number of items in the stack.</param>
public readonly record struct ItemStackDefinition(
    [property: Form("Item")] ContentId<ItemDefinition> Item,
    [property: Form("Amount", Min = 1, Start = 1)] int Amount
);
