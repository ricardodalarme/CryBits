using CryBits.Content.Definitions.Items;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Items and loot tables.</summary>
internal static class ItemKinds
{
    public static DefinitionKind Item(string group) =>
        new(typeof(ItemDefinition), group)
        {
            Layout = new FormLayout(
                new SectionLayout(
                    "General",
                    "Name",
                    "Description",
                    "Kind",
                    "Icon",
                    "Stackable",
                    "MaxStack",
                    "EquipSlot",
                    "RequiredClass"
                ),
                new SectionLayout("Trade", "Price", "Bound"),
                new SectionLayout("Use", "PotionExperience"),
                new SectionLayout("When used", "Effects"),
                new SectionLayout("Can be used only when", "UseConditions"),
                new SectionLayout("Attack", "Weapon", "Weapon.*"),
                new SectionLayout("Equipment bonuses", "Modifiers"),
                new SectionLayout("Look when equipped", "Appearance", "Appearance.*")
            ),
            Panels = static (context, _) =>
                [
                    new PreviewPanelViewModel("In-game preview", (item, content) =>
                        ItemPreview.Of(item, content, context.AssetThumbnail)
                    ),
                ],
            Subtitle = static (item, _) => DefinitionFormSchema.Humanize(((ItemDefinition)item).Kind.ToString()),
        };

    public static DefinitionKind LootTable(string group) =>
        new(typeof(LootTableDefinition), group)
        {
            Layout = new FormLayout(
                new SectionLayout("General", "Name", "Description", "Rolls", "NoRepeats"),
                new SectionLayout("Entries", "Entries")
            )
            {
                Tables = new Dictionary<string, TableStyle>
                {
                    ["Entries"] = new(["Item", "Table", "Weight", "ChancePerMille", "MinAmount", "MaxAmount"]),
                },
            },
            Panels = static (_, _) => [new LootPanelViewModel()],
            Subtitle = static (table, _) =>
                FormattableString.Invariant($"{((LootTableDefinition)table).Entries.Length} entries"),
        };
}
