using CryBits.Content.Definitions;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class LevelFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            Number(
                "Base experience",
                p => p.BaseExperience,
                (p, v) => Curve(p, baseExperience: v),
                hint: "Level 2 needs it plus one growth"
            ),
            Number(
                "Experience growth",
                p => p.ExperienceGrowthPerMille,
                (p, v) => Curve(p, growth: v),
                FormUnit.PerMille
            ),
            Number("Highest level", p => p.MaxLevel, (p, v) => Curve(p, maxLevel: v)),
            Number("Stat points per level", p => p.StatPointsPerLevel, (p, v) => Curve(p, statPoints: v)),
            Number("Party share", p => p.PartySharePercent, (p, v) => Curve(p, partyShare: v), FormUnit.Percent),
            Number(
                "Experience per level of difference",
                p => p.LevelDifferenceScalePercent,
                (p, v) => p with { LevelDifferenceScalePercent = v },
                FormUnit.Percent,
                "0 is off"
            ),
            Number(
                "Experience bonus",
                p => p.ExperienceBonusPerMille,
                (p, v) => p with { ExperienceBonusPerMille = v },
                FormUnit.PerMille,
                "100% is double"
            ),
            Number(
                "Party bonus per extra member",
                p => p.PartyBonusPerMemberPerMille,
                (p, v) => p with { PartyBonusPerMemberPerMille = v },
                FormUnit.PerMille
            ),
        ];

    // The constructor checks the curve; the values set afterwards must be carried over.
    private static ProgressionRules Curve(
        ProgressionRules rules,
        int? baseExperience = null,
        int? growth = null,
        int? maxLevel = null,
        int? statPoints = null,
        int? partyShare = null
    ) =>
        new(
            baseExperience ?? rules.BaseExperience,
            growth ?? rules.ExperienceGrowthPerMille,
            maxLevel ?? rules.MaxLevel,
            statPoints ?? rules.StatPointsPerLevel,
            partyShare ?? rules.PartySharePercent
        )
        {
            LevelDifferenceScalePercent = rules.LevelDifferenceScalePercent,
            ExperienceBonusPerMille = rules.ExperienceBonusPerMille,
            PartyBonusPerMemberPerMille = rules.PartyBonusPerMemberPerMille,
        };

    private static NumberRuleField Number(
        string label,
        Func<ProgressionRules, int> read,
        Func<ProgressionRules, int, ProgressionRules> write,
        FormUnit unit = FormUnit.None,
        string hint = ""
    ) =>
        new(
            new(label, r => read(r.Progression), (r, v) => r with { Progression = write(r.Progression, v) }, unit, hint)
        );
}
