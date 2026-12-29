using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One editable level reward.</summary>
internal sealed record LevelRewardRow
{
    public int Level { get; init; } = 2;

    public int StatPoints { get; init; }

    public ImmutableArray<EffectRow> Effects { get; init; } = [];
}

/// <summary>The fields of the class form that need their own rows or text format.</summary>
internal static class ClassFormFields
{
    internal static DefinitionFieldSpec ExperienceTable() =>
        new()
        {
            Name = "ExperienceTable",
            DisplayName = "Experience table",
            Category = "Growth",
            Description = "Total experience for level 2, 3, 4 and so on, separated by commas. Replaces the formula.",
            ValueType = typeof(string),
            Kind = DefinitionFieldKind.Text,
            Getter = static record =>
                string.Join(
                    ", ",
                    ((ClassDefinition)record).ExperienceTable.Select(static xp =>
                        xp.ToString(CultureInfo.InvariantCulture)
                    )
                ),
            Setter = static (record, value) =>
                ((ClassDefinition)record) with
                {
                    ExperienceTable = Parse(value as string),
                },
        };

    internal static DefinitionFieldSpec LevelRewards(ContentVocabulary? vocabulary = null)
    {
        var rules = vocabulary ?? ContentVocabulary.BuiltIn;
        return new()
        {
            Name = "LevelRewards",
            DisplayName = "Level rewards",
            Category = "Growth",
            Description = "What a character receives on reaching a level. It waits until the items fit in the bag.",
            ValueType = typeof(ImmutableArray<LevelRewardRow>),
            Kind = DefinitionFieldKind.List,
            ListRowType = typeof(LevelRewardRow),
            ListColumns =
            [
                new DefinitionListColumn
                {
                    Name = "Level",
                    DisplayName = "Level",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 2,
                    DefaultValue = 2,
                },
                new DefinitionListColumn
                {
                    Name = "StatPoints",
                    DisplayName = "Extra stat points",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 0,
                },
                RuleLists.Effects("Effects", "Rewards", rules),
            ],
            Getter = record =>
                ((ClassDefinition)record)
                    .LevelRewards.Select(reward => new LevelRewardRow
                    {
                        Level = reward.Level,
                        StatPoints = reward.StatPoints,
                        Effects = EffectRow.From(reward.Effects, rules),
                    })
                    .ToImmutableArray(),
            Setter = static (record, value) =>
                ((ClassDefinition)record) with
                {
                    LevelRewards = value is System.Collections.IEnumerable rows
                        ?
                        [
                            .. rows.OfType<LevelRewardRow>()
                                .Select(static row => new LevelRewardDefinition
                                {
                                    Level = row.Level,
                                    StatPoints = row.StatPoints,
                                    Effects = EffectRow.Build(row.Effects),
                                }),
                        ]
                        : [],
                },
        };
    }

    // Text that is not a number is kept out; the content check then reports a table that does not grow.
    private static ImmutableArray<long> Parse(string? text) =>
        [
            .. (text ?? string.Empty)
                .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static part =>
                    long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var xp) ? xp : 0
                ),
        ];
}
