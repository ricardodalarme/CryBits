using System.Collections.Immutable;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies the immutable map definition and its helpers.</summary>
public sealed class MapDefinitionTests
{
    /// <summary>A definition preserves every authored field.</summary>
    [Fact]
    public void Definition_preserves_authored_fields()
    {
        var definition = MapTestData.CreateDefinition();

        Assert.Equal(MapTestData.MapId, definition.Id);
        Assert.Equal(MapTestData.ZoneId, definition.Zone);
        Assert.Equal(new LocalizationKey("map.test.name"), definition.Name);
        Assert.Equal(MapTestData.Bounds, definition.Bounds);
        Assert.Equal(
            new MapEnvironment(
                MapTestData.AssetId,
                3,
                new ContentId<Content.Definitions.WeatherDefinition>(
                    Guid.Parse("5eaa0000-0000-4000-8000-000000000001")
                ),
                null
            ),
            definition.Environment
        );

        AssetId[] palette = [MapTestData.AssetId, MapTestData.OtherAssetId];
        Assert.Equal(palette, definition.AssetPalette);
        Assert.Equal(2, definition.AssetPaletteLength);
        Assert.Same(ChunkIndex.Empty, definition.Chunks);
        Assert.Single(definition.Spawns);
        Assert.Single(definition.Npcs);
        Assert.Single(definition.Warps);
        Assert.Equal(4, definition.Revision);
    }

    /// <summary>Omitted collections are normalized to empty instead of default arrays.</summary>
    [Fact]
    public void Omitted_collections_are_empty()
    {
        var definition = new MapDefinition
        {
            Layers = MapLayer.Defaults,
            Id = MapTestData.MapId,
            Zone = MapTestData.ZoneId,
            Name = new LocalizationKey("map.empty.name"),
            Bounds = TileRect.Zero,
            Environment = MapEnvironment.Default,
        };

        Assert.False(definition.AssetPalette.IsDefault);
        Assert.Equal([AssetId.Empty], definition.AssetPalette);
        Assert.False(definition.Spawns.IsDefault);
        Assert.Empty(definition.Spawns);
        Assert.False(definition.Npcs.IsDefault);
        Assert.Empty(definition.Npcs);
        Assert.False(definition.Warps.IsDefault);
        Assert.Empty(definition.Warps);
        Assert.Same(ChunkIndex.Empty, definition.Chunks);
        Assert.Equal(0, definition.Revision);
        Assert.Equal(MapEnvironment.Default, definition.Environment);
    }

    /// <summary>The bounds helper honors the half-open edges and negative origins.</summary>
    [Theory]
    [InlineData(-32, -32, true)]
    [InlineData(-1, 0, true)]
    [InlineData(95, 95, true)]
    [InlineData(96, 95, false)]
    [InlineData(95, 96, false)]
    [InlineData(-33, -32, false)]
    [InlineData(-32, -33, false)]
    public void Contains_uses_half_open_bounds(int x, int y, bool expected)
    {
        Assert.Equal(expected, MapTestData.CreateDefinition().Contains(new TilePosition(x, y)));
    }

    /// <summary>An empty bounds rectangle contains no tiles.</summary>
    [Fact]
    public void Empty_bounds_contain_nothing()
    {
        var definition = new MapDefinition
        {
            Layers = MapLayer.Defaults,
            Id = MapTestData.MapId,
            Zone = MapTestData.ZoneId,
            Name = new LocalizationKey("map.empty.name"),
            Bounds = TileRect.Zero,
            Environment = MapEnvironment.Default,
        };

        Assert.False(definition.Contains(TilePosition.Zero));
    }

    /// <summary>Palette indices are valid only inside the palette.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(-1, false)]
    [InlineData(int.MaxValue, false)]
    public void Asset_index_helper_checks_the_palette(int assetIndex, bool expected)
    {
        Assert.Equal(expected, MapTestData.CreateDefinition().IsValidAssetIndex(assetIndex));
    }

    /// <summary>An empty palette has no valid indices.</summary>
    [Fact]
    public void Empty_palette_has_no_valid_indices()
    {
        var definition = new MapDefinition
        {
            Layers = MapLayer.Defaults,
            Id = MapTestData.MapId,
            Zone = MapTestData.ZoneId,
            Name = new LocalizationKey("map.empty.name"),
            Bounds = TileRect.Zero,
            Environment = MapEnvironment.Default,
            AssetPalette = [],
        };

        Assert.False(definition.IsValidAssetIndex(0));
        Assert.False(definition.IsValidAssetIndex(ushort.MaxValue));
    }

    /// <summary>The palette limit matches the ushort tile index width.</summary>
    [Fact]
    public void Palette_limit_is_the_ushort_limit()
    {
        Assert.Equal(ushort.MaxValue, MapDefinition.MaxAssetPaletteLength);
        Assert.Equal(65535, MapDefinition.MaxAssetPaletteLength);
    }

    /// <summary>A palette exactly at the limit is accepted and one entry beyond is rejected.</summary>
    [Fact]
    public void Palette_limit_is_enforced_at_the_boundary()
    {
        var atLimit = ImmutableArray.CreateRange(
            Enumerable.Repeat(MapTestData.AssetId, MapDefinition.MaxAssetPaletteLength)
        );
        var definition = MapTestData.CreateDefinition() with { AssetPalette = atLimit };

        Assert.Equal(MapDefinition.MaxAssetPaletteLength, definition.AssetPaletteLength);
        Assert.True(definition.IsValidAssetIndex(MapDefinition.MaxAssetPaletteLength - 1));
        Assert.False(definition.IsValidAssetIndex(MapDefinition.MaxAssetPaletteLength));

        var beyondLimit = ImmutableArray.CreateRange(
            Enumerable.Repeat(MapTestData.AssetId, MapDefinition.MaxAssetPaletteLength + 1)
        );

        Assert.Throws<ArgumentOutOfRangeException>(() => CreateDefinitionWithPalette(beyondLimit));
    }

    /// <summary>Creates a definition with an explicit palette.</summary>
    /// <param name="palette">The palette to assign.</param>
    /// <returns>A definition carrying the palette.</returns>
    private static MapDefinition CreateDefinitionWithPalette(ImmutableArray<AssetId> palette) =>
        MapTestData.CreateDefinition() with
        {
            AssetPalette = palette,
        };

    /// <summary>A <c>with</c> expression that defaults a collection normalizes it to empty.</summary>
    [Fact]
    public void With_expressions_normalize_default_collections()
    {
        var definition = MapTestData.CreateDefinition() with
        {
            AssetPalette = default,
            Chunks = null!,
            Spawns = default,
            Npcs = default,
            Warps = default,
        };

        Assert.False(definition.AssetPalette.IsDefault);
        Assert.Empty(definition.AssetPalette);
        Assert.Equal(0, definition.AssetPaletteLength);
        Assert.Same(ChunkIndex.Empty, definition.Chunks);
        Assert.False(definition.Spawns.IsDefault);
        Assert.Empty(definition.Spawns);
        Assert.False(definition.Npcs.IsDefault);
        Assert.Empty(definition.Npcs);
        Assert.False(definition.Warps.IsDefault);
        Assert.Empty(definition.Warps);
    }

    /// <summary>
    /// Warps and spawns are the authored source of truth; the per-tile mirror is derived data.
    /// </summary>
    [Fact]
    public void Authored_collections_are_the_canonical_source()
    {
        var definition = MapTestData.CreateDefinition();

        Assert.Single(definition.Warps);
        Assert.Single(definition.Spawns);
        Assert.Single(definition.Npcs);

        // Materializing the compiler mirror does not mutate or replace the authored collections.
        var mirrored = new TileAttribute { Warp = definition.Warps[0].Target, Spawn = definition.Spawns[0] };

        Assert.Equal(definition.Warps[0].Target, mirrored.Warp);
        Assert.Equal(definition.Spawns[0], mirrored.Spawn);
        Assert.Single(definition.Warps);
        Assert.Single(definition.Spawns);
    }
}
