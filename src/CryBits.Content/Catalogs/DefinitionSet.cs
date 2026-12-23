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

    private ImmutableDictionary<Type, object> ModuleCatalogs { get; init; } = ImmutableDictionary<Type, object>.Empty;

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

    /// <summary>The catalog of one definition type, including the types modules add.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    /// <returns>The catalog, empty when the content holds none of that type.</returns>
    public DefinitionCatalog<T> Get<T>()
        where T : Definition<T> =>
        BuiltIn<T>()
        ?? (ModuleCatalogs.TryGetValue(typeof(T), out var catalog)
            ? (DefinitionCatalog<T>)catalog
            : DefinitionCatalog<T>.Empty);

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

        return this with { ModuleCatalogs = ModuleCatalogs.SetItem(typeof(T), catalog) };
    }

    private DefinitionCatalog<T>? BuiltIn<T>()
        where T : Definition<T> =>
        (object)Classes as DefinitionCatalog<T>
        ?? (object)Items as DefinitionCatalog<T>
        ?? (object)Npcs as DefinitionCatalog<T>
        ?? (object)Shops as DefinitionCatalog<T>
        ?? (object)Tilesets as DefinitionCatalog<T>
        ?? (object)Stats as DefinitionCatalog<T>
        ?? (object)Vitals as DefinitionCatalog<T>
        ?? (object)EquipmentSlots as DefinitionCatalog<T>
        ?? (object)ItemCategories as DefinitionCatalog<T>
        ?? (object)DamageTypes as DefinitionCatalog<T>
        ?? (object)Rarities as DefinitionCatalog<T>;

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
