using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>Turns dialogue conditions and effects into grid values and back.</summary>
internal sealed class DialogueRules(IProjectSession session)
{
    // Converts rule rows to grid values the same way the generated forms do.
    private readonly DefinitionForm _rules = new(typeof(ItemDefinition), session);
    private DefinitionListColumn ConditionList => RuleLists.Conditions("Conditions", "Only when", _vocabulary);
    private DefinitionListColumn EffectList => RuleLists.Effects("Effects", "Then", _vocabulary);
    private ContentVocabulary _vocabulary = session.Vocabulary;

    /// <summary>The columns of a condition list.</summary>
    public IReadOnlyList<FormColumn> ConditionColumns { get; private set; } = [];

    /// <summary>The columns of an effect list.</summary>
    public IReadOnlyList<FormColumn> EffectColumns { get; private set; } = [];

    public PropertyGridListValue ConditionValue(ImmutableArray<Condition> conditions) =>
        (PropertyGridListValue)
            _rules.GridValue(
                ConditionList with
                {
                    Getter = _ => ConditionRow.From(conditions, _vocabulary),
                },
                conditions
            )!;

    public PropertyGridListValue EffectValue(ImmutableArray<Effect> effects) =>
        (PropertyGridListValue)
            _rules.GridValue(EffectList with { Getter = _ => EffectRow.From(effects, _vocabulary) }, effects)!;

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

    public static DialogueCondition ConditionOf(ReferenceChoice quest, QuestState state, int minLevel) =>
        new(QuestOf(quest), state, minLevel);

    public static ContentId<QuestDefinition>? QuestOf(ReferenceChoice? choice)
    {
        if (choice is null || choice.IsNone || !Guid.TryParse(choice.Id, out var id))
        {
            return null;
        }

        return new ContentId<QuestDefinition>(id);
    }

    public void AttachSession(IProjectSession next)
    {
        _rules.AttachSession(next);
        _vocabulary = next.Vocabulary;
    }

    public void DetachSession() => _rules.DetachSession();

    public void Sync(ContentSnapshot? draft)
    {
        _rules.Sync(draft, null, sameId: true);
        ConditionColumns = ConditionList.NestedColumns.Select(_rules.GridColumn).ToArray();
        EffectColumns = EffectList.NestedColumns.Select(_rules.GridColumn).ToArray();
    }
}
