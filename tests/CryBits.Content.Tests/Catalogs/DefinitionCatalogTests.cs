using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Tests.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Catalogs;

/// <summary>Verifies immutable definition catalogs and the definition set.</summary>
public sealed class DefinitionCatalogTests
{
    /// <summary>The catalog looks up definitions by identity.</summary>
    [Fact]
    public void Catalog_looks_up_by_identity()
    {
        var item = DefinitionTestData.CreateItem();
        var catalog = new DefinitionCatalog<ItemDefinition>([item]);

        Assert.Equal(1, catalog.Count);
        Assert.Same(item, catalog.Get(DefinitionTestData.ItemId));
        Assert.True(catalog.TryGet(DefinitionTestData.ItemId, out var found));
        Assert.Same(item, found);
    }

    /// <summary>A missing identity returns false and no definition.</summary>
    [Fact]
    public void Catalog_reports_missing_identity()
    {
        var catalog = new DefinitionCatalog<ItemDefinition>([DefinitionTestData.CreateItem()]);
        var missing = new ContentId<ItemDefinition>(Guid.Parse("99999999-9999-9999-9999-999999999999"));

        Assert.False(catalog.TryGet(missing, out var definition));
        Assert.Null(definition);
        Assert.Throws<KeyNotFoundException>(() => catalog.Get(missing));
    }

    /// <summary>The catalog iterates in identity order regardless of insertion order.</summary>
    [Fact]
    public void Catalog_iterates_in_identity_order()
    {
        var low = new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var middle = new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var high = new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000003"));

        var catalog = new DefinitionCatalog<ItemDefinition>([
            DefinitionTestData.CreateItem(high),
            DefinitionTestData.CreateItem(low),
            DefinitionTestData.CreateItem(middle),
        ]);

        Assert.Equal(3, catalog.All.Length);
        Assert.Equal(low, catalog.All[0].Id);
        Assert.Equal(middle, catalog.All[1].Id);
        Assert.Equal(high, catalog.All[2].Id);

        var secondPass = catalog.All.ToArray();
        Assert.Equal(catalog.All.ToArray(), secondPass);
    }

    /// <summary>Two catalogs built in different insertion orders expose identical order.</summary>
    [Fact]
    public void Catalogs_are_deterministic_across_instances()
    {
        var low = new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var middle = new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var high = new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000003"));

        var forward = new DefinitionCatalog<ItemDefinition>([
            DefinitionTestData.CreateItem(low),
            DefinitionTestData.CreateItem(middle),
            DefinitionTestData.CreateItem(high),
        ]);

        var reversed = new DefinitionCatalog<ItemDefinition>([
            DefinitionTestData.CreateItem(high),
            DefinitionTestData.CreateItem(low),
            DefinitionTestData.CreateItem(middle),
        ]);

        Assert.Equal(forward.All.ToArray().Select(item => item.Id), reversed.All.ToArray().Select(item => item.Id));
        Assert.Equal(forward.Items.Select(item => item.Id), reversed.Items.Select(item => item.Id));
    }

    /// <summary>The items surface exposes the same order as the span surface.</summary>
    [Fact]
    public void Catalog_items_matches_all_order()
    {
        var catalog = new DefinitionCatalog<ItemDefinition>([
            DefinitionTestData.CreateItem(
                new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000002"))
            ),
            DefinitionTestData.CreateItem(
                new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000001"))
            ),
        ]);

        Assert.Equal(2, catalog.Items.Count);
        Assert.Equal(catalog.All[0].Id, catalog.Items[0].Id);
        Assert.Equal(catalog.All[1].Id, catalog.Items[1].Id);
        Assert.Empty(DefinitionCatalog<ItemDefinition>.Empty.Items);
    }

    /// <summary>Duplicate identities are rejected at construction.</summary>
    [Fact]
    public void Catalog_rejects_duplicate_identities()
    {
        var first = DefinitionTestData.CreateItem();
        var duplicate = DefinitionTestData.CreateItem();

        var exception = Assert.Throws<ArgumentException>(() =>
            new DefinitionCatalog<ItemDefinition>([first, duplicate])
        );

        Assert.Contains("Duplicate definition id", exception.Message);
    }

    /// <summary>Empty identities are rejected at construction.</summary>
    [Fact]
    public void Catalog_rejects_empty_identities()
    {
        var definition = DefinitionTestData.CreateItem(ContentId<ItemDefinition>.Empty);

        Assert.Throws<ArgumentException>(() => new DefinitionCatalog<ItemDefinition>([definition]));
    }

    /// <summary>Null entries and null sequences are rejected at construction.</summary>
    [Fact]
    public void Catalog_rejects_null_input()
    {
        Assert.Throws<ArgumentException>(() => new DefinitionCatalog<ItemDefinition>([null!]));
        Assert.Throws<ArgumentNullException>(() => new DefinitionCatalog<ItemDefinition>(null!));
    }

    /// <summary>The catalog copies its input and never observes later list mutations.</summary>
    [Fact]
    public void Catalog_copies_its_input()
    {
        var source = new List<ItemDefinition> { DefinitionTestData.CreateItem() };
        var catalog = new DefinitionCatalog<ItemDefinition>(source);
        var other = new ContentId<ItemDefinition>(Guid.Parse("99999999-9999-9999-9999-999999999999"));

        source.Add(DefinitionTestData.CreateItem(other));

        Assert.Equal(1, catalog.Count);
        Assert.False(catalog.TryGet(other, out _));
    }

    /// <summary>The empty catalog is usable and typed per definition kind.</summary>
    [Fact]
    public void Catalog_empty_is_usable()
    {
        Assert.Equal(0, DefinitionCatalog<ItemDefinition>.Empty.Count);
        Assert.True(DefinitionCatalog<ItemDefinition>.Empty.All.IsEmpty);
        Assert.False(DefinitionCatalog<ItemDefinition>.Empty.TryGet(DefinitionTestData.ItemId, out _));
        Assert.Equal(0, DefinitionCatalog<ClassDefinition>.Empty.Count);
    }

    /// <summary>The empty definition set exposes empty catalogs.</summary>
    [Fact]
    public void Definition_set_empty_exposes_empty_catalogs()
    {
        var set = DefinitionSet.Empty;

        Assert.Equal(0, set.Classes.Count);
        Assert.Equal(0, set.Items.Count);
        Assert.Equal(0, set.Npcs.Count);
        Assert.Equal(0, set.Shops.Count);
        Assert.Equal(0, set.Tilesets.Count);
        Assert.Throws<KeyNotFoundException>(() => set.Items.Get(DefinitionTestData.ItemId));
    }

    /// <summary>The definition set keeps the exact catalog instances it was given.</summary>
    [Fact]
    public void Definition_set_preserves_catalog_references()
    {
        var classes = new DefinitionCatalog<ClassDefinition>([DefinitionTestData.CreateClass()]);
        var items = new DefinitionCatalog<ItemDefinition>([DefinitionTestData.CreateItem()]);
        var npcs = new DefinitionCatalog<NpcDefinition>([DefinitionTestData.CreateNpc()]);
        var shops = new DefinitionCatalog<ShopDefinition>([DefinitionTestData.CreateShop()]);
        var tilesets = new DefinitionCatalog<TilesetDefinition>([DefinitionTestData.CreateTileset()]);

        var set = new DefinitionSet(classes, items, npcs, shops, tilesets);

        Assert.Same(classes, set.Classes);
        Assert.Same(items, set.Items);
        Assert.Same(npcs, set.Npcs);
        Assert.Same(shops, set.Shops);
        Assert.Same(tilesets, set.Tilesets);
        Assert.Equal(DefinitionTestData.ClassId, set.Classes.All[0].Id);
        Assert.Equal(DefinitionTestData.TilesetId, set.Tilesets.All[0].Id);
    }

    /// <summary>The definition set rejects null catalogs.</summary>
    [Fact]
    public void Definition_set_rejects_null_catalogs()
    {
        var classes = DefinitionCatalog<ClassDefinition>.Empty;
        var items = DefinitionCatalog<ItemDefinition>.Empty;
        var npcs = DefinitionCatalog<NpcDefinition>.Empty;
        var shops = DefinitionCatalog<ShopDefinition>.Empty;
        var tilesets = DefinitionCatalog<TilesetDefinition>.Empty;

        Assert.Throws<ArgumentNullException>(() => new DefinitionSet(null!, items, npcs, shops, tilesets));
        Assert.Throws<ArgumentNullException>(() => new DefinitionSet(classes, null!, npcs, shops, tilesets));
        Assert.Throws<ArgumentNullException>(() => new DefinitionSet(classes, items, null!, shops, tilesets));
        Assert.Throws<ArgumentNullException>(() => new DefinitionSet(classes, items, npcs, null!, tilesets));
        Assert.Throws<ArgumentNullException>(() => new DefinitionSet(classes, items, npcs, shops, null!));
    }
}
