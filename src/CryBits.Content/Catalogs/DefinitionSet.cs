using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Definitions.Tilesets;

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
        DefinitionCatalog<TilesetDefinition> tilesets
    )
    {
        Classes = classes;
        Items = items;
        Npcs = npcs;
        Shops = shops;
        Tilesets = tilesets;
    }

    private ImmutableDictionary<Type, IDefinitionCatalog> CatalogByType { get; init; } = [];

    /// <summary>
    /// The module definitions the game bundle carries, not yet read into catalogs, or <see langword="null"/>
    /// when the content did not come from a bundle that carries them.
    /// </summary>
    public ImmutableArray<ModuleDefinitionDocument>? ModuleDocuments { get; init; }

    /// <summary>The banks.</summary>
    public DefinitionCatalog<BankDefinition> Banks
    {
        get => Get<BankDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The crafting places.</summary>
    public DefinitionCatalog<CraftingStationDefinition> CraftingStations
    {
        get => Get<CraftingStationDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The recipes.</summary>
    public DefinitionCatalog<RecipeDefinition> Recipes
    {
        get => Get<RecipeDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The gathering spots.</summary>
    public DefinitionCatalog<GatheringDefinition> GatheringSpots
    {
        get => Get<GatheringDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The staff roles a game defines.</summary>
    public DefinitionCatalog<StaffRoleDefinition> StaffRoles
    {
        get => Get<StaffRoleDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The professions.</summary>
    public DefinitionCatalog<ProfessionDefinition> Professions
    {
        get => Get<ProfessionDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The gestures players can make.</summary>
    public DefinitionCatalog<EmoteDefinition> Emotes
    {
        get => Get<EmoteDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The dialogue catalog.</summary>
    public DefinitionCatalog<DialogueDefinition> Dialogues
    {
        get => Get<DialogueDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The quest catalog.</summary>
    public DefinitionCatalog<QuestDefinition> Quests
    {
        get => Get<QuestDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of content-defined stats, such as Luck and Stamina.</summary>
    public DefinitionCatalog<StatDefinition> Stats
    {
        get => Get<StatDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of content-defined vitals, such as Stamina or Hunger.</summary>
    public DefinitionCatalog<VitalDefinition> Vitals
    {
        get => Get<VitalDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of content-defined equipment slots, such as two ring slots.</summary>
    public DefinitionCatalog<EquipmentSlotDefinition> EquipmentSlots
    {
        get => Get<EquipmentSlotDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of item categories.</summary>
    public DefinitionCatalog<ItemCategoryDefinition> ItemCategories
    {
        get => Get<ItemCategoryDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of damage types, such as fire.</summary>
    public DefinitionCatalog<DamageTypeDefinition> DamageTypes
    {
        get => Get<DamageTypeDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of item rarities.</summary>
    public DefinitionCatalog<RarityDefinition> Rarities
    {
        get => Get<RarityDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of weathers.</summary>
    public DefinitionCatalog<WeatherDefinition> Weathers
    {
        get => Get<WeatherDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of named game variables and switches.</summary>
    public DefinitionCatalog<VariableDefinition> Variables
    {
        get => Get<VariableDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of status effects (buffs, debuffs, poisons, stuns, shields).</summary>
    public DefinitionCatalog<StatusDefinition> Statuses
    {
        get => Get<StatusDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The spells.</summary>
    public DefinitionCatalog<SpellDefinition> Spells
    {
        get => Get<SpellDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The persistent ground areas spells and effects leave behind.</summary>
    public DefinitionCatalog<AreaDefinition> Areas
    {
        get => Get<AreaDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The temporary summons spells and effects call.</summary>
    public DefinitionCatalog<SummonDefinition> Summons
    {
        get => Get<SummonDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The loot tables NPCs share.</summary>
    public DefinitionCatalog<LootTableDefinition> LootTables
    {
        get => Get<LootTableDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>Gets the map events.</summary>
    public DefinitionCatalog<EventDefinition> Events
    {
        get => Get<EventDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The visual effects.</summary>
    public DefinitionCatalog<VisualEffectDefinition> VisualEffects
    {
        get => Get<VisualEffectDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The catalog of one definition type, including the types modules add.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    /// <returns>The catalog, empty when the content holds none of that type.</returns>
    public DefinitionCatalog<T> Get<T>()
        where T : Definition<T> =>
        CatalogByType.TryGetValue(typeof(T), out var catalog)
            ? (DefinitionCatalog<T>)catalog
            : DefinitionCatalog<T>.Empty;

    /// <summary>The catalog of a definition type, or <see langword="null"/> when the set holds none.</summary>
    /// <param name="definitionType">The definition type.</param>
    public IDefinitionCatalog? Find(Type definitionType)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        return CatalogByType.GetValueOrDefault(definitionType);
    }

    /// <summary>Every catalog the set holds, the engine's types first.</summary>
    public IEnumerable<IDefinitionCatalog> Catalogs =>
        CatalogByType
            .Values.OrderBy(static catalog => ContentType.Of(catalog.DefinitionType).Order)
            .ThenBy(static catalog => catalog.DefinitionType.FullName, StringComparer.Ordinal);

    /// <summary>The catalogs of definition types modules add, in ordinal type-name order.</summary>
    public IEnumerable<IDefinitionCatalog> ModuleCatalogs =>
        CatalogByType
            .Values.Where(static catalog => !ContentType.Of(catalog.DefinitionType).IsBuiltIn)
            .OrderBy(static catalog => catalog.DefinitionType.FullName, StringComparer.Ordinal);

    /// <summary>A copy of this set that holds one definition type's catalog.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    /// <param name="catalog">The catalog, replacing any earlier one of the type.</param>
    public DefinitionSet With<T>(DefinitionCatalog<T> catalog)
        where T : Definition<T> => WithCatalog(catalog);

    /// <summary>A copy of this set with one catalog replaced.</summary>
    /// <param name="catalog">The catalog, replacing any earlier one of its definition type.</param>
    public DefinitionSet WithCatalog(IDefinitionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return this with { CatalogByType = CatalogByType.SetItem(catalog.DefinitionType, catalog) };
    }

    internal bool? Knows(Type definitionType, Guid id) =>
        Find(definitionType)?.Contains(id) ?? (ContentType.Of(definitionType).IsBuiltIn ? false : null);

    private ImmutableDictionary<Type, IDefinitionCatalog> Put(IDefinitionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return CatalogByType.SetItem(catalog.DefinitionType, catalog);
    }

    /// <summary>A set whose catalogs are all empty.</summary>
    public static DefinitionSet Empty { get; } =
        new(
            DefinitionCatalog<ClassDefinition>.Empty,
            DefinitionCatalog<ItemDefinition>.Empty,
            DefinitionCatalog<NpcDefinition>.Empty,
            DefinitionCatalog<ShopDefinition>.Empty,
            DefinitionCatalog<TilesetDefinition>.Empty
        );

    /// <summary>The class catalog.</summary>
    public DefinitionCatalog<ClassDefinition> Classes
    {
        get => Get<ClassDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The item catalog.</summary>
    public DefinitionCatalog<ItemDefinition> Items
    {
        get => Get<ItemDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The NPC catalog.</summary>
    public DefinitionCatalog<NpcDefinition> Npcs
    {
        get => Get<NpcDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The shop catalog.</summary>
    public DefinitionCatalog<ShopDefinition> Shops
    {
        get => Get<ShopDefinition>();
        init => CatalogByType = Put(value);
    }

    /// <summary>The tileset catalog.</summary>
    public DefinitionCatalog<TilesetDefinition> Tilesets
    {
        get => Get<TilesetDefinition>();
        init => CatalogByType = Put(value);
    }
}
