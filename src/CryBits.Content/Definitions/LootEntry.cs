using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// One independently rolled entry of an NPC loot table.
/// </summary>
/// <param name="Item">The item definition that is dropped.</param>
/// <param name="ChancePerMille">The drop chance in parts per thousand, from 0 to 1000.</param>
/// <param name="MinAmount">The inclusive minimum stack size.</param>
/// <param name="MaxAmount">The inclusive maximum stack size.</param>
public readonly record struct LootEntry(
    ContentId<ItemDefinition> Item,
    int ChancePerMille,
    int MinAmount,
    int MaxAmount);
