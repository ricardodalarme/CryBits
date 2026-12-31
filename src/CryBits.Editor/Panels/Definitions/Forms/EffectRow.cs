using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Stats;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One editable effect.</summary>
internal sealed record EffectRow : RuleRow
{
    public static ImmutableArray<EffectRow> From(
        ImmutableArray<Effect> effects,
        ContentVocabulary? vocabulary = null
    ) => effects.IsDefaultOrEmpty ? [] : [.. effects.Select(effect => From(effect, vocabulary))];

    public static ImmutableArray<Effect> Build(IEnumerable<EffectRow> rows)
    {
        var built = rows.Select(static row => row.ToEffect()).ToImmutableArray();
        return built.IsEmpty ? [] : built;
    }

    internal static EffectRow From(Effect effect, ContentVocabulary? vocabulary = null)
    {
        var row = RuleRows.From(effect, vocabulary);
        return new EffectRow
        {
            Kind = row.Kind,
            Values = row.Values,
            Original = row.Original,
        };
    }

    internal Effect ToEffect() =>
        Kind.Type is { } type
            ? (Effect)RuleRows.Build(type, Values)
            : Original as Effect ?? new ChangeVitalEffect(VitalKind.Hp, 1);

    internal override RuleRow WithValue(string path, object? value) =>
        this with
        {
            Values = Values.SetItem(path, value),
        };

    internal override RuleRow WithKind(RuleKindChoice kind) => this with { Kind = kind };
}
