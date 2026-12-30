using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Definitions.Side;
using CryBits.Editor.Panels.Previews;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Classes.</summary>
internal static class ClassKind
{
    public static DefinitionKind Create(string group) =>
        new(typeof(ClassDefinition), group)
        {
            Layout = new FormLayout(
                new SectionLayout("General", "Name", "Description", "AllowsMale", "AllowsFemale"),
                new BlockLayout(
                    new SectionLayout("Appearance", "Sprite", "FemaleSprite"),
                    new SectionLayout("Spawn", "StartMap", "StartPosition.*", "StartDirection")
                ),
                new SectionLayout(
                    "Class change",
                    "Locked",
                    "ParentClass",
                    "RequiredLevel",
                    "KeepLevelOnChange",
                    "ResetStatsOnChange"
                ),
                new SectionLayout("Growth", "StatPointsPerLevel", "ExperienceFormula"),
                new BlockLayout(
                    new SectionLayout("Base stats", "BaseStats.*"),
                    new SectionLayout("Base vitals", "BaseVitals.*")
                ),
                new SectionLayout("Attribute growth", "Modifiers"),
                new SectionLayout("Starting items", "StartingItems"),
                new SectionLayout("Level rewards", "LevelRewards"),
                new SectionLayout("Experience table", "ExperienceTable"),
                new SectionLayout("Looks offered", "Looks")
            ),
            Panels = static (context, _) => [new LookPanelViewModel(context.Images), new ClassStatsPanelViewModel()],
            Subtitle = static (hero, content) =>
                ((ClassDefinition)hero) is { ParentClass: { } parent }
                    ? $"From {DefinitionNames.Find(content, Content.Catalogs.ContentType.Of<ClassDefinition>(), parent.Value)}"
                : ((ClassDefinition)hero).Locked ? "Locked"
                : "Starting class",
        };
}
