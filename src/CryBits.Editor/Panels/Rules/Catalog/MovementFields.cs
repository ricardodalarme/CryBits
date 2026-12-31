using CryBits.Content.Definitions;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class MovementFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            Number(
                "Walk speed",
                m => m.WalkUnitsPerTick,
                (m, v) => new(v, m.RunUnitsPerTick, m.DiagonalCostNumerator, m.DiagonalCostDenominator)
            ),
            Number(
                "Run speed",
                m => m.RunUnitsPerTick,
                (m, v) => new(m.WalkUnitsPerTick, v, m.DiagonalCostNumerator, m.DiagonalCostDenominator)
            ),
        ];

    private static NumberRuleField Number(
        string label,
        Func<MovementRules, int> read,
        Func<MovementRules, int, MovementRules> write
    ) => new(new(label, r => read(r.Movement), (r, v) => r with { Movement = write(r.Movement, v) }, FormUnit.Speed));
}
