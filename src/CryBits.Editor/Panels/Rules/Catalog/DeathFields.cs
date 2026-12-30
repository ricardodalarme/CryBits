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
                "%",
                "Of the level"
            ),
            Number("Respawn after", d => d.RespawnSeconds, (d, v) => d with { RespawnSeconds = v }, "s"),
            Number(
                "Nothing lost below level",
                d => d.ProtectedBelowLevel,
                (d, v) => d with { ProtectedBelowLevel = v },
                hint: "0 is off"
            ),
        ];

    private static NumberRuleField Number(
        string label,
        Func<DeathRules, int> read,
        Func<DeathRules, int, DeathRules> write,
        string unit = "",
        string hint = ""
    ) => new(new(label, r => read(r.Death), (r, v) => r with { Death = write(r.Death, v) }, unit, hint));
}
