using CryBits.Content.Definitions.Quests;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions.Kinds;

internal static class QuestKind
{
    public static DefinitionKind Create(string group) =>
        new(typeof(QuestDefinition), group)
        {
            Layout = new FormLayout(
                new SectionLayout("General", "Name", "Description", "Repeat"),
                new SectionLayout("Requirements", "MinLevel", "Requires"),
                new SectionLayout("Can be started only when", "StartConditions"),
                new SectionLayout("Can be handed in only when", "CompleteConditions"),
                new SectionLayout("Objectives", "Objectives"),
                new SectionLayout("Rewards", "Experience", "Rewards")
            )
            {
                Tables = new Dictionary<string, TableStyle>
                {
                    ["Objectives"] = new(["Kill", "Item", "Count", "Talk", "Reach", "Variable"]),
                },
            },
            Panels = static (_, _) => [new PreviewPanelViewModel("Player sees", QuestPreview.Of)],
            Subtitle = static (quest, _) =>
                ((QuestDefinition)quest).Objectives.Length is var count && count == 1
                    ? "1 objective"
                    : FormattableString.Invariant($"{count} objectives"),
        };
}
