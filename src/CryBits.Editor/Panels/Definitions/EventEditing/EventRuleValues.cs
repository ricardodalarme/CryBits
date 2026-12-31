using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>Turns conditions and effects into the rows of the rule lists and back.</summary>
internal sealed class EventRuleValues(IProjectSession session)
{
    private IProjectSession _session = session;
    private readonly DefinitionForm _rules = new(typeof(ItemDefinition), session);

    /// <summary>The columns of a condition list.</summary>
    public IReadOnlyList<FormColumn> ConditionColumns { get; private set; } = [];

    /// <summary>The columns of an effect list.</summary>
    public IReadOnlyList<FormColumn> EffectColumns { get; private set; } = [];

    private DefinitionListColumn ConditionList => RuleLists.Conditions("Conditions", "Only when", _session.Vocabulary);

    private DefinitionListColumn EffectList => RuleLists.Effects("Effects", "Then", _session.Vocabulary);

    public PropertyGridListValue ConditionValue(ImmutableArray<Condition> conditions) =>
        (PropertyGridListValue)
            _rules.GridValue(
                ConditionList with
                {
                    Getter = _ => ConditionRow.From(conditions, _session.Vocabulary),
                },
                conditions
            )!;

    public PropertyGridListValue EffectValue(ImmutableArray<Effect> effects) =>
        (PropertyGridListValue)
            _rules.GridValue(EffectList with { Getter = _ => EffectRow.From(effects, _session.Vocabulary) }, effects)!;

    public ImmutableArray<Condition> ConditionsOf(PropertyGridListValue value) =>
        ConditionRow.Build(
            (ImmutableArray<ConditionRow>)
                _rules.ModelValue(
                    ConditionList with
                    {
                        Getter = static _ => ImmutableArray<ConditionRow>.Empty,
                    },
                    value,
                    value
                )!
        );

    public ImmutableArray<Effect> EffectsOf(PropertyGridListValue value) =>
        EffectRow.Build(
            (ImmutableArray<EffectRow>)
                _rules.ModelValue(
                    EffectList with
                    {
                        Getter = static _ => ImmutableArray<EffectRow>.Empty,
                    },
                    value,
                    value
                )!
        );

    public void AttachSession(IProjectSession session)
    {
        _session = session;
        _rules.AttachSession(session);
    }

    public void DetachSession() => _rules.DetachSession();

    public void Sync(ContentSnapshot? draft)
    {
        _rules.Sync(draft, null, sameId: true);
        ConditionColumns = [.. ConditionList.NestedColumns.Select(_rules.GridColumn)];
        EffectColumns = [.. EffectList.NestedColumns.Select(_rules.GridColumn)];
    }
}
