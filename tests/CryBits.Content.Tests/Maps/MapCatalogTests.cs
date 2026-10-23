using CryBits.Content.Maps;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies the immutable map catalog.</summary>
public sealed class MapCatalogTests
{
    /// <summary>The empty catalog has no maps.</summary>
    [Fact]
    public void Empty_catalog_has_no_maps()
    {
        var catalog = MapCatalog.Empty;

        Assert.Equal(0, catalog.Count);
        Assert.True(catalog.All.IsEmpty);
        Assert.False(catalog.TryGet(MapTestData.MapId, out var map));
        Assert.Null(map);
        Assert.Throws<KeyNotFoundException>(() => catalog.Get(MapTestData.MapId));
    }

    /// <summary>Lookup returns the map with the requested identity.</summary>
    [Fact]
    public void Lookup_returns_the_matching_map()
    {
        var first = MapTestData.CreateContent(MapTestData.MapId);
        var second = MapTestData.CreateContent(MapTestData.OtherMapId);
        var catalog = new MapCatalog([first, second]);

        Assert.Equal(2, catalog.Count);
        Assert.Same(first, catalog.Get(MapTestData.MapId));
        Assert.Same(second, catalog.Get(MapTestData.OtherMapId));
        Assert.True(catalog.TryGet(MapTestData.MapId, out var found));
        Assert.Same(first, found);
        Assert.False(catalog.TryGet(MapTestData.ThirdMapId, out var missing));
        Assert.Null(missing);
    }

    /// <summary>Maps iterate in identity order regardless of input order.</summary>
    [Fact]
    public void Maps_are_sorted_by_identity()
    {
        var catalog = new MapCatalog(
        [
            MapTestData.CreateContent(MapTestData.ThirdMapId),
            MapTestData.CreateContent(MapTestData.MapId),
            MapTestData.CreateContent(MapTestData.OtherMapId),
        ]);

        MapId[] expected = [MapTestData.ThirdMapId, MapTestData.MapId, MapTestData.OtherMapId];
        Assert.Equal(expected, catalog.All.ToArray().Select(content => content.Definition.Id));
    }

    /// <summary>Duplicate identities are rejected.</summary>
    [Fact]
    public void Duplicate_identities_are_rejected()
    {
        var first = MapTestData.CreateContent(MapTestData.MapId);
        var second = MapTestData.CreateContent(MapTestData.MapId);

        Assert.Throws<ArgumentException>(() => new MapCatalog([first, second]));
    }

    /// <summary>Empty identities are rejected.</summary>
    [Fact]
    public void Empty_identities_are_rejected()
    {
        var content = MapTestData.CreateContent(MapId.Empty);

        Assert.Throws<ArgumentException>(() => new MapCatalog([content]));
    }

    /// <summary>Null sequences and null entries are rejected.</summary>
    [Fact]
    public void Null_inputs_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => new MapCatalog(null!));
        Assert.Throws<ArgumentException>(() => new MapCatalog([null!]));
    }

    /// <summary>The list view matches the span view and preserves identity order.</summary>
    [Fact]
    public void Items_matches_the_sorted_span()
    {
        var catalog = new MapCatalog(
        [
            MapTestData.CreateContent(MapTestData.OtherMapId),
            MapTestData.CreateContent(MapTestData.MapId),
        ]);

        Assert.Equal(2, catalog.Items.Count);
        Assert.Equal(catalog.All.ToArray(), catalog.Items);
        Assert.Same(catalog.Get(MapTestData.MapId), catalog.Items[0]);
        Assert.Same(catalog.Get(MapTestData.OtherMapId), catalog.Items[1]);
    }
}
