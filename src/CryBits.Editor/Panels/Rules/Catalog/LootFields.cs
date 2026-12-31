using CryBits.Content.Definitions;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class LootFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            new NumberRuleField(
                new(
                    "Drop chance",
                    r => r.Loot.GlobalChanceMultiplierPerMille,
                    (r, v) => r with { Loot = new LootRules(v) },
                    FormUnit.PerMille
                )
            ),
            new NumberRuleField(
                new(
                    "Buy price",
                    r => r.Shops.BuyMultiplierPerMille,
                    (r, v) => r with { Shops = new ShopRules(v, r.Shops.SellMultiplierPerMille) },
                    FormUnit.PerMille
                )
            ),
            new NumberRuleField(
                new(
                    "Sell price",
                    r => r.Shops.SellMultiplierPerMille,
                    (r, v) => r with { Shops = new ShopRules(r.Shops.BuyMultiplierPerMille, v) },
                    FormUnit.PerMille
                )
            ),
        ];
}
