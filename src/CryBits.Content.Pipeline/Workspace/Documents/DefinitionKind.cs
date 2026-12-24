using CryBits.Content.Definitions;

namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>
/// The kind of content definition a <see cref="DocumentPath"/> addresses.
/// </summary>
/// <remarks>
/// Definition identities are phantom-typed by their definition type, but a document path is an
/// untyped key. This enumeration is the runtime discriminator that keeps a class identity from
/// aliasing an item identity with the same UUID.
/// </remarks>
public enum DefinitionKind : byte
{
    /// <summary>No definition kind. The value of <c>default</c> and never a valid definition path.</summary>
    None = 0,

    /// <summary>A <see cref="ClassDefinition"/>.</summary>
    Class = 1,

    /// <summary>An <see cref="ItemDefinition"/>.</summary>
    Item = 2,

    /// <summary>An <see cref="NpcDefinition"/>.</summary>
    Npc = 3,

    /// <summary>A <see cref="ShopDefinition"/>.</summary>
    Shop = 4,

    /// <summary>A <see cref="TilesetDefinition"/>.</summary>
    Tileset = 5,

    /// <summary>A <see cref="DialogueDefinition"/>.</summary>
    Dialogue = 6,

    /// <summary>A <see cref="QuestDefinition"/>.</summary>
    Quest = 7,

    /// <summary>A <see cref="StatDefinition"/>.</summary>
    Stat = 8,

    /// <summary>A <see cref="VitalDefinition"/>.</summary>
    Vital = 9,

    /// <summary>An <see cref="EquipmentSlotDefinition"/>.</summary>
    EquipmentSlot = 10,

    /// <summary>An <see cref="ItemCategoryDefinition"/>.</summary>
    ItemCategory = 11,

    /// <summary>A <see cref="DamageTypeDefinition"/>.</summary>
    DamageType = 12,

    /// <summary>A <see cref="RarityDefinition"/>.</summary>
    Rarity = 13,

    /// <summary>A <see cref="VariableDefinition"/>.</summary>
    Variable = 15,

    /// <summary>A <see cref="StatusDefinition"/>.</summary>
    Status = 16,

    /// <summary>A spell.</summary>
    Spell = 17,

    /// <summary>A loot table.</summary>
    LootTable = 21,

    /// <summary>A map event.</summary>
    Event = 22,

    /// <summary>A visual effect.</summary>
    VisualEffect = 23,

    /// <summary>A definition type a module adds, identified by its content name.</summary>
    Module = 14,

    /// <summary>A <see cref="WeatherDefinition"/>.</summary>
    Weather = 20,
}

/// <summary>
/// Maps definition types to their <see cref="DefinitionKind"/> discriminator.
/// </summary>
internal static class DefinitionKinds
{
    /// <summary>Resolves the kind of a phantom-typed definition.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    /// <returns>The matching discriminator.</returns>
    /// <exception cref="InvalidOperationException">The type is not a known content definition.</exception>
    internal static DefinitionKind Of<T>()
        where T : Definition<T> =>
        typeof(T) switch
        {
            var type when type == typeof(ClassDefinition) => DefinitionKind.Class,
            var type when type == typeof(ItemDefinition) => DefinitionKind.Item,
            var type when type == typeof(NpcDefinition) => DefinitionKind.Npc,
            var type when type == typeof(ShopDefinition) => DefinitionKind.Shop,
            var type when type == typeof(TilesetDefinition) => DefinitionKind.Tileset,
            var type when type == typeof(DialogueDefinition) => DefinitionKind.Dialogue,
            var type when type == typeof(QuestDefinition) => DefinitionKind.Quest,
            var type when type == typeof(StatDefinition) => DefinitionKind.Stat,
            var type when type == typeof(VitalDefinition) => DefinitionKind.Vital,
            var type when type == typeof(EquipmentSlotDefinition) => DefinitionKind.EquipmentSlot,
            var type when type == typeof(ItemCategoryDefinition) => DefinitionKind.ItemCategory,
            var type when type == typeof(DamageTypeDefinition) => DefinitionKind.DamageType,
            var type when type == typeof(RarityDefinition) => DefinitionKind.Rarity,
            var type when type == typeof(WeatherDefinition) => DefinitionKind.Weather,
            var type when type == typeof(VariableDefinition) => DefinitionKind.Variable,
            var type when type == typeof(StatusDefinition) => DefinitionKind.Status,
            var type when type == typeof(SpellDefinition) => DefinitionKind.Spell,
            var type when type == typeof(LootTableDefinition) => DefinitionKind.LootTable,
            var type when type == typeof(EventDefinition) => DefinitionKind.Event,
            var type when type == typeof(VisualEffectDefinition) => DefinitionKind.VisualEffect,
            _ => DefinitionKind.Module,
        };

    /// <summary>Resolves the definition type of a discriminator.</summary>
    /// <param name="kind">The discriminator.</param>
    /// <returns>The matching definition type.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The discriminator is not a definition kind.</exception>
    internal static Type TypeOf(DefinitionKind kind) =>
        kind switch
        {
            DefinitionKind.Class => typeof(ClassDefinition),
            DefinitionKind.Item => typeof(ItemDefinition),
            DefinitionKind.Npc => typeof(NpcDefinition),
            DefinitionKind.Shop => typeof(ShopDefinition),
            DefinitionKind.Tileset => typeof(TilesetDefinition),
            DefinitionKind.Dialogue => typeof(DialogueDefinition),
            DefinitionKind.Quest => typeof(QuestDefinition),
            DefinitionKind.Stat => typeof(StatDefinition),
            DefinitionKind.Vital => typeof(VitalDefinition),
            DefinitionKind.EquipmentSlot => typeof(EquipmentSlotDefinition),
            DefinitionKind.ItemCategory => typeof(ItemCategoryDefinition),
            DefinitionKind.DamageType => typeof(DamageTypeDefinition),
            DefinitionKind.Rarity => typeof(RarityDefinition),
            DefinitionKind.Weather => typeof(WeatherDefinition),
            DefinitionKind.Variable => typeof(VariableDefinition),
            DefinitionKind.Status => typeof(StatusDefinition),
            DefinitionKind.Spell => typeof(SpellDefinition),
            DefinitionKind.LootTable => typeof(LootTableDefinition),
            DefinitionKind.Event => typeof(EventDefinition),
            DefinitionKind.VisualEffect => typeof(VisualEffectDefinition),
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "The value is not a content definition kind."),
        };
}
