using CryBits.Content.Definitions;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class VitalsFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            Number(
                "Time between regeneration",
                r => r.RegenIntervalTicks,
                (r, v) => new(v, r.HpPerRegen, r.MpPerRegen),
                FormUnit.Ticks
            ),
            Number("HP regenerated", r => r.HpPerRegen, (r, v) => new(r.RegenIntervalTicks, v, r.MpPerRegen)),
            Number("MP regenerated", r => r.MpPerRegen, (r, v) => new(r.RegenIntervalTicks, r.HpPerRegen, v)),
        ];

    private static NumberRuleField Number(
        string label,
        Func<VitalsRules, int> read,
        Func<VitalsRules, int, VitalsRules> write,
        FormUnit unit = FormUnit.None
    ) => new(new(label, r => read(r.Vitals), (r, v) => r with { Vitals = write(r.Vitals, v) }, unit));
}
