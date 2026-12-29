using CryBits.Client.Interface;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;

namespace CryBits.Client.Items;

/// <summary>How an item's square looks, wherever it is shown.</summary>
public static class ItemLooks
{
    /// <summary>The rarity step of an item.</summary>
    /// <param name="content">The game's content.</param>
    /// <param name="item">The item.</param>
    public static ItemRarity Rarity(ContentSnapshot content, ItemDefinition item) =>
        item.Rarity is { } id && content.Definitions.Rarities.TryGet(id, out var rarity) && rarity is not null
            ? rarity.Key switch
            {
                "uncommon" => ItemRarity.Uncommon,
                "rare" => ItemRarity.Rare,
                "epic" => ItemRarity.Epic,
                "legendary" => ItemRarity.Legendary,
                _ => ItemRarity.Common,
            }
            : ItemRarity.Common;

    /// <summary>The colour of an item's rarity, when the game gives one.</summary>
    /// <param name="content">The game's content.</param>
    /// <param name="item">The item.</param>
    public static LookTint? Tint(ContentSnapshot content, ItemDefinition item) =>
        item.Rarity is { } id && content.Definitions.Rarities.TryGet(id, out var rarity) && rarity is not null
            ? rarity.Color
            : null;
}
