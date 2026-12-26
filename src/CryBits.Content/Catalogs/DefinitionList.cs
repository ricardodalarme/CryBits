using CryBits.Content.Definitions;
using System.Collections.Immutable;
using System.Text.Json;

namespace CryBits.Content.Catalogs;

/// <summary>
/// One built-in content type: its record and the list name it has in files. This table is the only place a
/// content type is named; bundles and tools walk it.
/// </summary>
public abstract class DefinitionList
{
    private DefinitionList(string name, Type recordType)
    {
        Name = name;
        RecordType = recordType;
    }

    /// <summary>The name of the list in files, such as <c>items</c>.</summary>
    public string Name { get; }

    /// <summary>The record one entry of the list is.</summary>
    public Type RecordType { get; }

    /// <summary>Every built-in content type, in the order a bundle holds them.</summary>
    public static ImmutableArray<DefinitionList> All { get; } =
    [
        new Of<ClassDefinition>("classes", set => set.Classes, (set, list) => set with { Classes = list }),
        new Of<ItemDefinition>("items", set => set.Items, (set, list) => set with { Items = list }),
        new Of<NpcDefinition>("npcs", set => set.Npcs, (set, list) => set with { Npcs = list }),
        new Of<ShopDefinition>("shops", set => set.Shops, (set, list) => set with { Shops = list }),
        new Of<TilesetDefinition>("tilesets", set => set.Tilesets, (set, list) => set with { Tilesets = list }),
        new Of<DialogueDefinition>("dialogues", set => set.Dialogues, (set, list) => set with { Dialogues = list }),
        new Of<QuestDefinition>("quests", set => set.Quests, (set, list) => set with { Quests = list }),
        new Of<StatDefinition>("stats", set => set.Stats, (set, list) => set with { Stats = list }),
        new Of<VitalDefinition>("vitals", set => set.Vitals, (set, list) => set with { Vitals = list }),
        new Of<EquipmentSlotDefinition>("equipmentSlots", set => set.EquipmentSlots, (set, list) => set with { EquipmentSlots = list }),
        new Of<ItemCategoryDefinition>("itemCategories", set => set.ItemCategories, (set, list) => set with { ItemCategories = list }),
        new Of<DamageTypeDefinition>("damageTypes", set => set.DamageTypes, (set, list) => set with { DamageTypes = list }),
        new Of<RarityDefinition>("rarities", set => set.Rarities, (set, list) => set with { Rarities = list }),
        new Of<WeatherDefinition>("weathers", set => set.Weathers, (set, list) => set with { Weathers = list }),
        new Of<VariableDefinition>("variables", set => set.Variables, (set, list) => set with { Variables = list }),
        new Of<StatusDefinition>("statuses", set => set.Statuses, (set, list) => set with { Statuses = list }),
        new Of<SpellDefinition>("spells", set => set.Spells, (set, list) => set with { Spells = list }),
        new Of<LootTableDefinition>("lootTables", set => set.LootTables, (set, list) => set with { LootTables = list }),
        new Of<EventDefinition>("events", set => set.Events, (set, list) => set with { Events = list }),
        new Of<VisualEffectDefinition>("visualEffects", set => set.VisualEffects, (set, list) => set with { VisualEffects = list }),
    ];

    /// <summary>The list that holds a record type, or <see langword="null"/> for a module's type.</summary>
    /// <param name="recordType">The record type.</param>
    public static DefinitionList? Holding(Type recordType)
    {
        foreach (DefinitionList list in All)
        {
            if (list.RecordType == recordType)
            {
                return list;
            }
        }

        return null;
    }

    /// <summary>The catalog of this type in a set.</summary>
    /// <param name="set">The definitions.</param>
    public abstract IDefinitionCatalog Catalog(DefinitionSet set);

    /// <summary>The definitions of this type in a set.</summary>
    /// <param name="set">The definitions.</param>
    public abstract IEnumerable<object> Items(DefinitionSet set);

    /// <summary>A set whose list of this type is the given definitions.</summary>
    /// <param name="set">The set to start from.</param>
    /// <param name="definitions">Records of <see cref="RecordType"/>.</param>
    /// <exception cref="ArgumentException">Two of them have the same identity, or one has none.</exception>
    public abstract DefinitionSet With(DefinitionSet set, IEnumerable<object> definitions);

    /// <summary>The identity of one definition of this type.</summary>
    /// <param name="definition">A record of <see cref="RecordType"/>.</param>
    public abstract Guid IdOf(object definition);

    // Both ends of the bundle's definitions section; the records are its format.
    internal abstract void Write(Utf8JsonWriter writer, DefinitionSet set, JsonSerializerOptions options);

    internal abstract DefinitionSet Read(ref Utf8JsonReader reader, DefinitionSet set, JsonSerializerOptions options);

    private sealed class Of<T>(
        string name,
        Func<DefinitionSet, DefinitionCatalog<T>> get,
        Func<DefinitionSet, DefinitionCatalog<T>, DefinitionSet> put) : DefinitionList(name, typeof(T))
        where T : Definition<T>
    {
        public override IDefinitionCatalog Catalog(DefinitionSet set)
        {
            ArgumentNullException.ThrowIfNull(set);
            return get(set);
        }

        public override IEnumerable<object> Items(DefinitionSet set) => ((DefinitionCatalog<T>)Catalog(set)).Items;

        public override DefinitionSet With(DefinitionSet set, IEnumerable<object> definitions) =>
            put(set, new DefinitionCatalog<T>(definitions.Cast<T>()));

        public override Guid IdOf(object definition) => ((T)definition).Id.Value;

        internal override void Write(Utf8JsonWriter writer, DefinitionSet set, JsonSerializerOptions options)
        {
            writer.WritePropertyName(Name);
            JsonSerializer.Serialize(writer, get(set).Items, options);
        }

        internal override DefinitionSet Read(ref Utf8JsonReader reader, DefinitionSet set, JsonSerializerOptions options) =>
            put(set, new DefinitionCatalog<T>(
                JsonSerializer.Deserialize<T[]>(ref reader, options) ?? throw new JsonException($"'{Name}' is null.")));
    }
}
