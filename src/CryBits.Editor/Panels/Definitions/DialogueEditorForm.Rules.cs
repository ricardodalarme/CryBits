using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class DialogueEditorForm : ViewModelBase
{
    // Converts rule rows to grid values the same way the generated forms do.
    private readonly DefinitionForm _rules = new(typeof(ItemDefinition));
    private DefinitionListColumn ConditionList => RuleLists.Conditions("Conditions", "Only when", _vocabulary);
    private DefinitionListColumn EffectList => RuleLists.Effects("Effects", "Then", _vocabulary);
    private ContentVocabulary _vocabulary = ContentVocabulary.BuiltIn;

    /// <summary>The columns of a condition list.</summary>
    public IReadOnlyList<PropertyGridListColumn> ConditionColumns { get; private set; } = [];

    /// <summary>The columns of an effect list.</summary>
    public IReadOnlyList<PropertyGridListColumn> EffectColumns { get; private set; } = [];

    private PropertyGridListValue ConditionValue(ImmutableArray<Condition> conditions) =>
        (PropertyGridListValue)
            _rules.GridValue(
                ConditionList with
                {
                    Getter = _ => ConditionRow.From(conditions, _vocabulary),
                },
                conditions
            )!;

    private PropertyGridListValue EffectValue(ImmutableArray<Effect> effects) =>
        (PropertyGridListValue)
            _rules.GridValue(EffectList with { Getter = _ => EffectRow.From(effects, _vocabulary) }, effects)!;

    private ImmutableArray<Condition> ConditionsOf(PropertyGridListValue value) =>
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

    private ImmutableArray<Effect> EffectsOf(PropertyGridListValue value) =>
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

    private static DialogueCondition ConditionOf(ReferenceChoice quest, QuestState state, int minLevel) =>
        new(QuestOf(quest), state, minLevel);

    private static ContentId<QuestDefinition>? QuestOf(ReferenceChoice? choice)
    {
        if (choice is null || choice.IsNone || !Guid.TryParse(choice.Id, out var id))
        {
            return null;
        }

        return new ContentId<QuestDefinition>(id);
    }
}
