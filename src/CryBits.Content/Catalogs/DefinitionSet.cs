using CryBits.Content.Definitions;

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
