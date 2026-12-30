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
        new(typeof(StaffRoleDefinition), Characters),
        ItemKinds.Item(Economy),
        new(typeof(ItemCategoryDefinition), Economy),
        new(typeof(EquipmentSlotDefinition), Economy),
        new(typeof(RarityDefinition), Economy),
        ItemKinds.LootTable(Economy),
        new(typeof(ShopDefinition), Economy),
        new(typeof(BankDefinition), Economy),
        new(typeof(CraftingStationDefinition), Crafting),
        new(typeof(ProfessionDefinition), Crafting),
        new(typeof(RecipeDefinition), Crafting),
        StatKind.Create(Combat),
        new(typeof(VitalDefinition), Combat),
        new(typeof(DamageTypeDefinition), Combat),
        new(typeof(StatusDefinition), Combat),
        SpellKind.Create(Combat),
        new(typeof(AreaDefinition), Combat),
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
        new(typeof(WeatherDefinition), World),
        new(typeof(ChatChannelDefinition), World),
    ];
}
