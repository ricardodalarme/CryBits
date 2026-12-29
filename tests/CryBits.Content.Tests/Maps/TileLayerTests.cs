using System.Collections.Immutable;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps.Tiles;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies the structure-of-arrays tile layer.</summary>
public sealed class TileLayerTests
{
    /// <summary>The empty layer carries no arrays and no tiles.</summary>
    [Fact]
    public void Empty_layer_has_no_tiles()
    {
        var layer = TileLayer.Empty;

        Assert.True(layer.IsEmpty);
        Assert.False(layer.AssetIndex.IsDefault);
        Assert.Empty(layer.AssetIndex);
        Assert.Empty(layer.SourceX);
        Assert.Empty(layer.SourceY);
        Assert.Empty(layer.Flags);
    }

    /// <summary>An empty layer rejects tile reads.</summary>
    [Fact]
    public void Empty_layer_rejects_reads()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TileLayer.Empty[0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => TileLayer.Empty.GetTile(0, 0));
    }

    /// <summary>Default arrays are normalized to the empty layer instead of a default array.</summary>
    [Fact]
    public void Default_arrays_become_the_empty_layer()
    {
        var layer = new TileLayer(default, default, default, default);

        Assert.True(layer.IsEmpty);
        Assert.False(layer.AssetIndex.IsDefault);
        Assert.False(layer.SourceX.IsDefault);
        Assert.False(layer.SourceY.IsDefault);
        Assert.False(layer.Flags.IsDefault);
    }

    /// <summary>A complete layer preserves every structure-of-arrays value.</summary>
    [Fact]
    public void Complete_layer_preserves_tiles()
    {
        var layer = CreateFullLayer();

        Assert.False(layer.IsEmpty);
        Assert.Equal(TileLayer.Length, layer.AssetIndex.Length);
        Assert.Equal(TileLayer.Length, layer.SourceX.Length);
        Assert.Equal(TileLayer.Length, layer.SourceY.Length);
        Assert.Equal(TileLayer.Length, layer.Flags.Length);

        var first = layer[0];
        Assert.Equal((ushort)0, first.AssetIndex);
        Assert.Equal((ushort)0, first.SourceX);
        Assert.Equal((ushort)0, first.SourceY);
        Assert.Equal(TileFlags.None, first.Flags);

        var last = layer[TileLayer.Length - 1];
        Assert.Equal((ushort)1023, last.AssetIndex);
        Assert.Equal((ushort)1023, last.SourceX);
        Assert.Equal((ushort)(1023 / 256), last.SourceY);
        Assert.Equal(TileFlags.Animated, last.Flags);
    }

    /// <summary>Reading by local coordinates agrees with the local-index indexer.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(31, 0)]
    [InlineData(0, 31)]
    [InlineData(31, 31)]
    [InlineData(5, 7)]
    public void Tile_reads_by_coordinate_match_the_indexer(int x, int y)
    {
        var layer = CreateFullLayer();

        Assert.Equal(layer[TileGeometry.LocalIndex(x, y)], layer.GetTile(x, y));
    }

    /// <summary>Tile reads outside the chunk are rejected.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(1024)]
    public void Indexer_rejects_out_of_range_indices(int localIndex)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateFullLayer()[localIndex]);
    }

    /// <summary>Tile reads outside the chunk are rejected by coordinate.</summary>
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(32, 0)]
    [InlineData(0, 32)]
    public void Tile_reads_reject_out_of_range_coordinates(int x, int y)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateFullLayer().GetTile(x, y));
    }

    /// <summary>Arrays with different lengths are rejected.</summary>
    [Fact]
    public void Validate_rejects_mismatched_array_lengths()
    {
        var assetIndex = ImmutableArray.CreateRange(Enumerable.Range(0, TileLayer.Length).Select(i => (ushort)i));
        var bytes = ImmutableArray.CreateRange(Enumerable.Repeat((ushort)0, TileLayer.Length));
        var shortFlags = ImmutableArray.CreateRange(Enumerable.Repeat(TileFlags.None, TileLayer.Length - 1));

        Assert.Throws<ArgumentException>(() => new TileLayer(assetIndex, bytes, bytes, shortFlags));
        Assert.Throws<ArgumentException>(() => TileLayer.Validate(assetIndex, bytes, bytes, shortFlags));
    }

    /// <summary>A layer is either empty or complete, never partially filled.</summary>
    [Fact]
    public void Validate_rejects_partial_layers()
    {
        var ten = ImmutableArray.CreateRange(Enumerable.Repeat((ushort)0, 10));
        var tenBytes = ImmutableArray.CreateRange(Enumerable.Repeat((ushort)0, 10));
        var tenFlags = ImmutableArray.CreateRange(Enumerable.Repeat(TileFlags.None, 10));

        Assert.Throws<ArgumentException>(() => new TileLayer(ten, tenBytes, tenBytes, tenFlags));
        Assert.Throws<ArgumentException>(() => TileLayer.Validate(ten, tenBytes, tenBytes, tenFlags));
    }

    /// <summary>Validation accepts the empty and complete shapes.</summary>
    [Fact]
    public void Validate_accepts_empty_and_complete_layers()
    {
        TileLayer.Validate(default, default, default, default);

        var full = CreateFullLayer();
        TileLayer.Validate(full.AssetIndex, full.SourceX, full.SourceY, full.Flags);
    }

    /// <summary>Builds a layer where every tile has a distinct asset index.</summary>
    /// <returns>A complete layer with 1024 tiles.</returns>
    private static TileLayer CreateFullLayer() =>
        new(
            [.. Enumerable.Range(0, TileLayer.Length).Select(i => (ushort)i)],
            [.. Enumerable.Range(0, TileLayer.Length).Select(i => (ushort)i)],
            [.. Enumerable.Range(0, TileLayer.Length).Select(i => (ushort)(i / 256))],
            [
                .. Enumerable
                    .Range(0, TileLayer.Length)
                    .Select(i => i == TileLayer.Length - 1 ? TileFlags.Animated : TileFlags.None),
            ]
        );
}
