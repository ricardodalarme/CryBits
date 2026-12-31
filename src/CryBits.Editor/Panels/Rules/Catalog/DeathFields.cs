using CryBits.Content.Definitions;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class DeathFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            Number(
                    "Experience lost",
                    d => d.ExperiencePercent,
                    (d, v) => d with { ExperiencePercent = v },
                    FormUnit.Percent,
                    "Of the level"
                )
                .Range(0, 100),
            Number("Respawn after", d => d.RespawnSeconds, (d, v) => d with { RespawnSeconds = v }, FormUnit.Seconds)
                .Range(0, DeathRules.MaxRespawnSeconds),
            Number(
                    "Nothing lost below level",
                    d => d.ProtectedBelowLevel,
                    (d, v) => d with { ProtectedBelowLevel = v },
                    hint: "0 is off"
                )
                .Range(0),
        ];

    private static NumberRuleField Number(
        string label,
        Func<DeathRules, int> read,
        Func<DeathRules, int, DeathRules> write,
        FormUnit unit = FormUnit.None,
        string hint = ""
    ) => new(new(label, r => read(r.Death), (r, v) => r with { Death = write(r.Death, v) }, unit, hint));
}
