using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Definitions.Side;
using CryBits.Editor.Panels.Previews;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Every built-in kind with its group, in the order of the tree. A new kind is one line here.</summary>
internal static class BuiltInDefinitionKinds
{
    private const string Characters = "Characters";
    private const string Economy = "Items and economy";
    private const string Crafting = "Crafting";
    private const string Combat = "Combat";
    private const string Story = "Story";
    private const string World = "World";

    public static IReadOnlyList<DefinitionKind> All { get; } =
    [
        ClassKind.Create(Characters),
        NpcKind.Create(Characters),
        new(typeof(SummonDefinition), Characters),
        Previewed<StaffRoleDefinition>(Characters, KindPreviews.StaffRole),
        ItemKinds.Item(Economy),
        new(typeof(ItemCategoryDefinition), Economy),
        new(typeof(EquipmentSlotDefinition), Economy),
        Previewed<RarityDefinition>(Economy, KindPreviews.Rarity),
        ItemKinds.LootTable(Economy),
        Previewed<ShopDefinition>(Economy, KindPreviews.Shop),
        new(typeof(BankDefinition), Economy),
        new(typeof(CraftingStationDefinition), Crafting),
        Previewed<ProfessionDefinition>(Crafting, KindPreviews.Profession),
        Previewed<RecipeDefinition>(Crafting, KindPreviews.Recipe),
        StatKind.Create(Combat),
        Previewed<VitalDefinition>(Combat, KindPreviews.Vital),
        Previewed<DamageTypeDefinition>(Combat, KindPreviews.DamageType),
        new(typeof(StatusDefinition), Combat),
        SpellKind.Create(Combat),
        Previewed<AreaDefinition>(Combat, KindPreviews.Area),
        new(typeof(VisualEffectDefinition), Combat)
        {
            HasPresets = true,
            Editor = static (context, kind) => new VisualEffectDefinitionEditor(context, kind),
        },
        new(typeof(DialogueDefinition), Story)
        {
            Editor = static (context, _) => new DialogueDefinitionEditor(context),
        },
        QuestKind.Create(Story),
        new(typeof(CutsceneDefinition), Story)
        {
            Layout = new FormLayout(
                new SectionLayout("Step", "Steps"),
                new SectionLayout("Settings", "Name", "Description")
            ),
            Editor = static (context, kind) => new CutsceneDefinitionEditor(context, kind),
        },
        new(typeof(VariableDefinition), Story),
        new(typeof(EventDefinition), Story) { Editor = static (context, _) => new EventDefinitionEditor(context) },
        new(typeof(WeatherDefinition), World)
        {
            Panels = static (context, _) => [new WeatherPanelViewModel(context.Images)],
        },
    ];

    private static DefinitionKind Previewed<T>(string group, Func<object, ContentSnapshot, Preview> read) =>
        new(typeof(T), group) { Panels = (_, _) => [new PreviewPanelViewModel("Preview", read)] };
}
