using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using static CryBits.Editor.Panels.Rules.Catalog.RuleInputs;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class ClockFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            Number(
                    "Day length",
                    c => c.DayMinutes,
                    (c, v) => c with { DayMinutes = Within(v, ClockRules.MaxDayMinutes) },
                    FormUnit.Minutes,
                    "Real minutes, 0 is no clock"
                )
                .Range(0, ClockRules.MaxDayMinutes),
            Number("Start hour", c => c.StartHour, (c, v) => c with { StartHour = Within(v, 23) }, FormUnit.Hours)
                .Range(0, 23),
            Number("Night ends at", c => c.DawnHour, (c, v) => c with { DawnHour = Within(v, 23) }, FormUnit.Hours)
                .Range(0, 23),
            Number("Night begins at", c => c.DuskHour, (c, v) => c with { DuskHour = Within(v, 23) }, FormUnit.Hours)
                .Range(0, 23),
            Number(
                    "Night darkness",
                    c => c.NightDarkness,
                    (c, v) => c with { NightDarkness = Within(v, 100) },
                    hint: "0 to 100"
                )
                .Range(0, 100),
        ];

    private static NumberRuleField Number(
        string label,
        Func<ClockRules, int> read,
        Func<ClockRules, int, ClockRules> write,
        FormUnit unit = FormUnit.None,
        string hint = ""
    ) => new(new(label, r => read(r.Clock), (r, v) => r with { Clock = write(r.Clock, v) }, unit, hint));
}
