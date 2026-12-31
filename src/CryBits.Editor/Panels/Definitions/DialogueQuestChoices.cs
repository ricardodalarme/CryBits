using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Quests;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The quests a dialogue line can name, including ones that are gone.</summary>
internal static class DialogueQuestChoices
{
    public static IReadOnlyList<ReferenceChoice> Build(ContentSnapshot? draft, DialogueDefinition? dialogue)
    {
        var choices = new List<ReferenceChoice> { ReferenceChoice.None };
        if (draft is not null)
        {
            foreach (var quest in draft.Definitions.Get<QuestDefinition>().Items)
            {
                choices.Add(
                    new ReferenceChoice(
                        quest.Id.Value.ToString("D"),
                        DefinitionLabel.For(quest.Id.Value, quest.Name, draft.Localization)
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

        return choices;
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
}
