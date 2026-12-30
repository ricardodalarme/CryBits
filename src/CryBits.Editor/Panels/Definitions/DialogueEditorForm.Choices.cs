using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class DialogueEditorForm : ViewModelBase
{
    /// <summary>The quest choices offered by condition and quest fields.</summary>
    public IReadOnlyList<ReferenceChoice> QuestChoices { get; private set; } = [];

    /// <summary>The quest states offered by a condition.</summary>
    public IReadOnlyList<QuestState> QuestStates => States;

    private void RefreshLocalizedTexts(LocalizationSet previous)
    {
        void Refresh(DialogueNodeRow node)
        {
            if (node.TextKey is { IsEmpty: false } nodeKey)
            {
                var before = GameText.Read(previous, nodeKey);
                var after = GameText.Read(_localization, nodeKey);
                if (
                    !string.Equals(before, after, StringComparison.Ordinal)
                    && string.Equals(node.Text, before, StringComparison.Ordinal)
                )
                {
                    node.Text = after;
                }
            }

            foreach (var choice in node.Choices)
            {
                if (choice.TextKey is not { IsEmpty: false } choiceKey)
                {
                    continue;
                }

                var before = GameText.Read(previous, choiceKey);
                var after = GameText.Read(_localization, choiceKey);
                if (
                    !string.Equals(before, after, StringComparison.Ordinal)
                    && string.Equals(choice.Text, before, StringComparison.Ordinal)
                )
                {
                    choice.Text = after;
                }
            }
        }

        foreach (var node in _nodes)
        {
            Refresh(node);
        }

        BuildQuestChoices(_baseRecord);
        OnPropertyChanged(nameof(QuestChoices));
    }

    /// <summary>Refreshes the quest picker choices and node target choices without discarding edits.</summary>
    public void RefreshChoices()
    {
        if (_draft is not null)
        {
            BuildQuestChoices(_baseRecord);
            OnPropertyChanged(nameof(QuestChoices));
            foreach (var node in _nodes)
            {
                node.NotifyQuestChoices();
                foreach (var choice in node.Choices)
                {
                    choice.NotifyQuestChoices();
                }
            }

            RefreshNextChoices();
        }

        RefreshIssues();
    }

    private void BuildQuestChoices(DialogueDefinition? dialogue)
    {
        var choices = new List<ReferenceChoice> { ReferenceChoice.None };
        if (_draft is not null)
        {
            foreach (var quest in _draft.Definitions.Get<QuestDefinition>().Items)
            {
                choices.Add(
                    new ReferenceChoice(
                        quest.Id.Value.ToString("D"),
                        DefinitionLabel.For(quest.Id.Value, quest.Name, _draft.Localization)
                    )
                );
            }

            if (dialogue is not null)
            {
                var known = choices
                    .Select(static choice => choice.Id ?? string.Empty)
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var questId in QuestIdsOf(dialogue))
                {
                    var key = questId.Value.ToString("D");
                    if (known.Add(key))
                    {
                        choices.Add(new ReferenceChoice(key, FormattableString.Invariant($"Missing quest {key[..8]}")));
                    }
                }
            }
        }

        QuestChoices = choices;
    }

    private static IEnumerable<ContentId<QuestDefinition>> QuestIdsOf(DialogueDefinition dialogue)
    {
        foreach (var node in dialogue.Nodes)
        {
            if (node.When.Quest is { } nodeQuest)
            {
                yield return nodeQuest;
            }

            foreach (var choice in node.Choices)
            {
                if (choice.When.Quest is { } conditionQuest)
                {
                    yield return conditionQuest;
                }

                if (choice.StartsQuest is { } starts)
                {
                    yield return starts;
                }

                if (choice.FinishesQuest is { } finishes)
                {
                    yield return finishes;
                }
            }
        }
    }

    private LocalizationKey WriteText(LocalizationKey? current, string text, string suffix, List<WorkspaceEdit> edits)
    {
        var (key, edit) = GameText.Write(_localization, current ?? LocalizationKey.Empty, text, "dialogue", suffix);
        if (edit is not null)
        {
            edits.Add(edit);
        }

        return key;
    }
}
