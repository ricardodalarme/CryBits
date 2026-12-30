using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class SizeFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            Number("Bag slots", s => s.BagSlots, (s, v) => s with { BagSlots = v }).Range(1, SizeRules.MaxBagSlots),
            Number("Hotbar slots", s => s.HotbarSlots, (s, v) => s with { HotbarSlots = v })
                .Range(1, SizeRules.MaxHotbarSlots),
            Number("Quest log slots", s => s.QuestSlots, (s, v) => s with { QuestSlots = v })
                .Range(1, SizeRules.MaxQuestSlots),
        ];

    private static NumberRuleField Number(
        string label,
        Func<SizeRules, int> read,
        Func<SizeRules, int, SizeRules> write
    ) => new(new(label, r => read(r.Sizes), (r, v) => r with { Sizes = write(r.Sizes, v) }));
}
