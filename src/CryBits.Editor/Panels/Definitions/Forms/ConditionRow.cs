using System.Collections.Immutable;
using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One editable condition.</summary>
internal sealed record ConditionRow : RuleRow
{
    public static ImmutableArray<ConditionRow> From(
        ImmutableArray<Condition> conditions,
        ContentVocabulary? vocabulary = null
    ) => conditions.IsDefaultOrEmpty ? [] : [.. conditions.Select(condition => From(condition, vocabulary))];

    public static ImmutableArray<Condition> Build(IEnumerable<ConditionRow> rows)
    {
        var built = rows.Select(static row => row.ToCondition()).ToImmutableArray();
        return built.IsEmpty ? [] : built;
    }

    internal static ConditionRow From(Condition condition, ContentVocabulary? vocabulary = null)
    {
        var row = RuleRows.From(condition, vocabulary);
        return new ConditionRow
        {
            Kind = row.Kind,
            Values = row.Values,
            Original = row.Original,
        };
    }

    internal Condition ToCondition() =>
        Kind.Type is { } type ? (Condition)RuleRows.Build(type, Values) : Original as Condition ?? new LevelCondition();

    internal override RuleRow WithValue(string path, object? value) =>
        this with
        {
            Values = Values.SetItem(path, value),
        };

    internal override RuleRow WithKind(RuleKindChoice kind) => this with { Kind = kind };
}
