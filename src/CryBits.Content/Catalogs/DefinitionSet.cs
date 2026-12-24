using CryBits.Content.Definitions;
using System.Collections.Immutable;

namespace CryBits.Content.Catalogs;

/// <summary>
/// Every definition catalog carried by a content snapshot.
/// </summary>
/// <remarks>
/// The set is immutable and holds catalogs only; it never mutates them. It performs no I/O and can
/// be shared across threads.
/// </remarks>
public sealed record DefinitionSet
{
    /// <summary>Creates a definition set from its catalogs.</summary>
    /// <param name="classes">The class catalog.</param>
    /// <param name="items">The item catalog.</param>
    /// <param name="npcs">The NPC catalog.</param>
    /// <param name="shops">The shop catalog.</param>
    /// <param name="tilesets">The tileset catalog.</param>
    /// <exception cref="ArgumentNullException">A catalog is <see langword="null"/>.</exception>
    public DefinitionSet(
        DefinitionCatalog<ClassDefinition> classes,
        DefinitionCatalog<ItemDefinition> items,
        DefinitionCatalog<NpcDefinition> npcs,
        DefinitionCatalog<ShopDefinition> shops,
        DefinitionCatalog<TilesetDefinition> tilesets)
    {
        ArgumentNullException.ThrowIfNull(classes);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(npcs);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(tilesets);

        Classes = classes;
        Items = items;
        Npcs = npcs;
        Shops = shops;
        Tilesets = tilesets;
    }

    private ImmutableDictionary<Type, IDefinitionCatalog> ModuleCatalogByType { get; init; } =
        ImmutableDictionary<Type, IDefinitionCatalog>.Empty;

    /// <summary>
    /// The module definitions the game bundle carries, not yet read into catalogs, or <see langword="null"/>
    /// when the content did not come from a bundle that carries them.
    /// </summary>
    public ImmutableArray<ModuleDefinitionDocument>? ModuleDocuments { get; init; }

    /// <summary>The dialogue catalog.</summary>
    public DefinitionCatalog<DialogueDefinition> Dialogues { get; init; } =
        DefinitionCatalog<DialogueDefinition>.Empty;

    /// <summary>The quest catalog.</summary>
    public DefinitionCatalog<QuestDefinition> Quests { get; init; } = DefinitionCatalog<QuestDefinition>.Empty;

    /// <summary>The catalog of content-defined stats, such as Luck and Stamina.</summary>
    public DefinitionCatalog<StatDefinition> Stats { get; init; } = DefinitionCatalog<StatDefinition>.Empty;

    /// <summary>The catalog of content-defined vitals, such as Stamina or Hunger.</summary>
    public DefinitionCatalog<VitalDefinition> Vitals { get; init; } = DefinitionCatalog<VitalDefinition>.Empty;

    /// <summary>The catalog of content-defined equipment slots, such as two ring slots.</summary>
    public DefinitionCatalog<EquipmentSlotDefinition> EquipmentSlots { get; init; } =
        DefinitionCatalog<EquipmentSlotDefinition>.Empty;

    /// <summary>The catalog of item categories.</summary>
    public DefinitionCatalog<ItemCategoryDefinition> ItemCategories { get; init; } =
        DefinitionCatalog<ItemCategoryDefinition>.Empty;

    /// <summary>The catalog of damage types, such as fire.</summary>
    public DefinitionCatalog<DamageTypeDefinition> DamageTypes { get; init; } =
        DefinitionCatalog<DamageTypeDefinition>.Empty;

    /// <summary>The catalog of item rarities.</summary>
    public DefinitionCatalog<RarityDefinition> Rarities { get; init; } = DefinitionCatalog<RarityDefinition>.Empty;

    /// <summary>The catalog of weathers.</summary>
    public DefinitionCatalog<WeatherDefinition> Weathers { get; init; } = DefinitionCatalog<WeatherDefinition>.Empty;
    /// <summary>The catalog of named game variables and switches.</summary>
    public DefinitionCatalog<VariableDefinition> Variables { get; init; } = DefinitionCatalog<VariableDefinition>.Empty;

    /// <summary>The catalog of status effects (buffs, debuffs, poisons, stuns, shields).</summary>
    public DefinitionCatalog<StatusDefinition> Statuses { get; init; } = DefinitionCatalog<StatusDefinition>.Empty;

    /// <summary>The spells.</summary>
    public DefinitionCatalog<SpellDefinition> Spells { get; init; } = DefinitionCatalog<SpellDefinition>.Empty;

    /// <summary>The loot tables NPCs share.</summary>
    public DefinitionCatalog<LootTableDefinition> LootTables { get; init; } =
        DefinitionCatalog<LootTableDefinition>.Empty;
    /// <summary>Gets the map events.</summary>
    public DefinitionCatalog<EventDefinition> Events { get; init; } = DefinitionCatalog<EventDefinition>.Empty;

    /// <summary>The visual effects.</summary>
    public DefinitionCatalog<VisualEffectDefinition> VisualEffects { get; init; } =
        DefinitionCatalog<VisualEffectDefinition>.Empty;

    /// <summary>The catalog of one definition type, including the types modules add.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    /// <returns>The catalog, empty when the content holds none of that type.</returns>
    public DefinitionCatalog<T> Get<T>()
        where T : Definition<T> =>
        BuiltIn<T>()
        ?? (ModuleCatalogByType.TryGetValue(typeof(T), out var catalog)
            ? (DefinitionCatalog<T>)catalog
            : DefinitionCatalog<T>.Empty);

    /// <summary>The catalogs of definition types modules add, in ordinal type-name order.</summary>
    public IEnumerable<IDefinitionCatalog> ModuleCatalogs =>
        ModuleCatalogByType.Values
            .Where(static catalog => !IsBuiltInType(catalog.DefinitionType))
            .OrderBy(static catalog => catalog.DefinitionType.FullName, StringComparer.Ordinal);

    /// <summary>The catalog of a definition type a module adds.</summary>
    /// <param name="definitionType">The definition type.</param>
    /// <returns>The catalog, or <see langword="null"/> when the set holds none of that type.</returns>
    public IDefinitionCatalog? GetModuleCatalog(Type definitionType)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        return !IsBuiltInType(definitionType) && ModuleCatalogByType.TryGetValue(definitionType, out var catalog)
            ? catalog
            : null;
    }

    /// <summary>A copy of this set that also holds the catalog of a definition type a module adds.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    /// <param name="catalog">The catalog, replacing any earlier one of the type.</param>
    /// <exception cref="ArgumentException">The type is one of the engine's own catalogs.</exception>
    public DefinitionSet With<T>(DefinitionCatalog<T> catalog)
        where T : Definition<T>
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (BuiltIn<T>() is not null)
        {
            throw new ArgumentException($"{typeof(T).Name} has its own property on the set.", nameof(catalog));
        }

        return this with { ModuleCatalogByType = ModuleCatalogByType.SetItem(typeof(T), catalog) };
    }

    /// <summary>A copy of this set that also holds the catalog of a definition type a module adds.</summary>
    /// <param name="catalog">The catalog, replacing any earlier one of its definition type.</param>
    /// <exception cref="ArgumentNullException"><paramref name="catalog"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The catalog is not for a definition type a module adds, or its type is one of the engine's own
    /// catalogs.
    /// </exception>
    public DefinitionSet WithModuleCatalog(IDefinitionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (IsBuiltInType(catalog.DefinitionType))
        {
            throw new ArgumentException(
                $"{catalog.DefinitionType.Name} has its own property on the set.",
                nameof(catalog));
        }

        return this with { ModuleCatalogByType = ModuleCatalogByType.SetItem(catalog.DefinitionType, catalog) };
    }

    private static bool IsBuiltInType(Type type) =>
        type == typeof(ClassDefinition) ||
        type == typeof(ItemDefinition) ||
        type == typeof(NpcDefinition) ||
        type == typeof(ShopDefinition) ||
        type == typeof(TilesetDefinition) ||
        type == typeof(DialogueDefinition) ||
        type == typeof(QuestDefinition) ||
        type == typeof(StatDefinition) ||
        type == typeof(VitalDefinition) ||
        type == typeof(EquipmentSlotDefinition) ||
        type == typeof(ItemCategoryDefinition) ||
        type == typeof(DamageTypeDefinition) ||
        type == typeof(RarityDefinition) ||
        type == typeof(WeatherDefinition) ||
        type == typeof(VariableDefinition) ||
        type == typeof(StatusDefinition) ||
        type == typeof(SpellDefinition) ||
        type == typeof(LootTableDefinition) ||
        type == typeof(EventDefinition) ||
        type == typeof(VisualEffectDefinition);

    /// <summary>Whether an id exists; <see langword="null"/> when the set has no catalog of the type.</summary>
    internal bool? Knows(Type definitionType, Guid id)
    {
        IDefinitionCatalog? catalog =
            definitionType == typeof(ClassDefinition) ? Classes
            : definitionType == typeof(ItemDefinition) ? Items
            : definitionType == typeof(NpcDefinition) ? Npcs
            : definitionType == typeof(ShopDefinition) ? Shops
            : definitionType == typeof(TilesetDefinition) ? Tilesets
            : definitionType == typeof(DialogueDefinition) ? Dialogues
            : definitionType == typeof(QuestDefinition) ? Quests
            : definitionType == typeof(StatDefinition) ? Stats
            : definitionType == typeof(VitalDefinition) ? Vitals
            : definitionType == typeof(EquipmentSlotDefinition) ? EquipmentSlots
            : definitionType == typeof(ItemCategoryDefinition) ? ItemCategories
            : definitionType == typeof(DamageTypeDefinition) ? DamageTypes
            : definitionType == typeof(RarityDefinition) ? Rarities
            : definitionType == typeof(WeatherDefinition) ? Weathers
            : definitionType == typeof(VariableDefinition) ? Variables
            : definitionType == typeof(StatusDefinition) ? Statuses
            : definitionType == typeof(SpellDefinition) ? Spells
            : definitionType == typeof(LootTableDefinition) ? LootTables
            : definitionType == typeof(EventDefinition) ? Events
            : definitionType == typeof(VisualEffectDefinition) ? VisualEffects
            : GetModuleCatalog(definitionType);
        return catalog?.Contains(id);
    }

    private DefinitionCatalog<T>? BuiltIn<T>()
        where T : Definition<T> =>
        (object)Classes as DefinitionCatalog<T>
        ?? (object)Items as DefinitionCatalog<T>
        ?? (object)Npcs as DefinitionCatalog<T>
        ?? (object)Shops as DefinitionCatalog<T>
        ?? (object)Tilesets as DefinitionCatalog<T>
        ?? (object)Dialogues as DefinitionCatalog<T>
        ?? (object)Quests as DefinitionCatalog<T>
        ?? (object)Stats as DefinitionCatalog<T>
        ?? (object)Vitals as DefinitionCatalog<T>
        ?? (object)EquipmentSlots as DefinitionCatalog<T>
        ?? (object)ItemCategories as DefinitionCatalog<T>
        ?? (object)DamageTypes as DefinitionCatalog<T>
        ?? (object)Rarities as DefinitionCatalog<T>
        ?? (object)Weathers as DefinitionCatalog<T>
        ?? (object)Variables as DefinitionCatalog<T>
        ?? (object)Statuses as DefinitionCatalog<T>
        ?? (object)Spells as DefinitionCatalog<T>
        ?? (object)LootTables as DefinitionCatalog<T>
        ?? (object)Events as DefinitionCatalog<T>
        ?? (object)VisualEffects as DefinitionCatalog<T>;

    /// <summary>A set whose catalogs are all empty.</summary>
    public static DefinitionSet Empty { get; } = new(
        DefinitionCatalog<ClassDefinition>.Empty,
        DefinitionCatalog<ItemDefinition>.Empty,
        DefinitionCatalog<NpcDefinition>.Empty,
        DefinitionCatalog<ShopDefinition>.Empty,
        DefinitionCatalog<TilesetDefinition>.Empty);

    /// <summary>The class catalog.</summary>
    public DefinitionCatalog<ClassDefinition> Classes { get; }

    /// <summary>The item catalog.</summary>
    public DefinitionCatalog<ItemDefinition> Items { get; }

    /// <summary>The NPC catalog.</summary>
    public DefinitionCatalog<NpcDefinition> Npcs { get; }

    /// <summary>The shop catalog.</summary>
    public DefinitionCatalog<ShopDefinition> Shops { get; }

    /// <summary>The tileset catalog.</summary>
    public DefinitionCatalog<TilesetDefinition> Tilesets { get; }
}
