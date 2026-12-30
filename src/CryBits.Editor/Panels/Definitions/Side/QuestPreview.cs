using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>The quest as the player's quest log shows it before any progress.</summary>
internal static class QuestPreview
{
    public static Preview Of(object definition, ContentSnapshot content)
    {
        var quest = (QuestDefinition)definition;
        var lines = new List<PreviewLine>
        {
            new(DefinitionLabel.For(quest.Id.Value, quest.Name, content.Localization), IsTitle: true),
        };
        lines.AddRange(
            quest.Objectives.Select(objective => new PreviewLine(
                FormattableString.Invariant($"{Goal(objective, content)} 0 / {objective.Count}")
            ))
        );
        return new Preview(lines);
    }

    private static string Goal(QuestObjective objective, ContentSnapshot content)
    {
        if (!objective.Label.IsEmpty && content.Localization.Get(objective.Label) is { Length: > 0 } text)
        {
            return text;
        }

        return objective switch
        {
            { Kill: { } npc } => $"Defeat {Name<NpcDefinition>(content, npc.Value)}",
            { Item: { } item } => $"Bring {Name<ItemDefinition>(content, item.Value)}",
            { Talk: { } npc } => $"Talk to {Name<NpcDefinition>(content, npc.Value)}",
            { Reach: { } map } => $"Go to {DefinitionNames.FindMap(content, map.Value) ?? "a map"}",
            { Variable: { Length: > 0 } variable } => variable,
            _ => "Objective",
        };
    }

    private static string Name<T>(ContentSnapshot content, Guid id)
        where T : Content.Definitions.Definition<T> => DefinitionNames.Find(content, ContentType.Of<T>(), id) ?? "?";
}
