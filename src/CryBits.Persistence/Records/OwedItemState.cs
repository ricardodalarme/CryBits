using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Persistence.Records;

/// <summary>Items a character is owed and gets back when it enters the world.</summary>
/// <param name="Item">The item.</param>
/// <param name="Amount">How many are owed.</param>
/// <param name="MaxStack">The most one inventory slot holds of it.</param>
public readonly record struct OwedItemState(ContentId<ItemDefinition> Item, int Amount, int MaxStack);
