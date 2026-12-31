using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>Makes the editable rows of a node and its choices.</summary>
internal static class DialogueRows
{
    public static DialogueNodeRow Create(
        DialogueEditorForm form,
        DialogueRules rules,
        LocalizationSet localization,
        DialogueNode node
    )
    {
        var row = new DialogueNodeRow(form)
        {
            Key = node.Key,
            TextKey = node.Text,
            Text = GameText.Read(localization, node.Text),
            ConditionQuest = form.QuestChoiceFor(node.When.Quest),
            ConditionState = node.When.Is,
            ConditionMinLevel = node.When.MinLevel,
            Conditions = rules.ConditionValue(node.Conditions),
        };
        foreach (var choice in node.Choices)
        {
            row.Choices.Add(
                new DialogueChoiceRow(form, row)
                {
                    TextKey = choice.Text,
                    Text = GameText.Read(localization, choice.Text),
                    LockedKey = choice.LockedText,
                    LockedText = GameText.Read(localization, choice.LockedText),
                    ConditionQuest = form.QuestChoiceFor(choice.When.Quest),
                    ConditionState = choice.When.Is,
                    ConditionMinLevel = choice.When.MinLevel,
                    Conditions = rules.ConditionValue(choice.Conditions),
                    Effects = rules.EffectValue(choice.Effects),
                    Next = DialogueNextChoices.For(choice.Next),
                    OpensShop = choice.OpensShop,
                    StartsQuest = form.QuestChoiceFor(choice.StartsQuest),
                    FinishesQuest = form.QuestChoiceFor(choice.FinishesQuest),
                }
            );
        }

        return row;
    }
}
