using CryBits.Content.Definitions.Items;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Previews;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Items.</summary>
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
            Panels = static (context, _) => [new LookPanelViewModel(context.Images)],
            Subtitle = static (item, _) => DefinitionFormSchema.Humanize(((ItemDefinition)item).Kind.ToString()),
        };
}
