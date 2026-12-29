using CryBits.Content.Maps.Tiles;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies the chunk-local tile geometry helpers.</summary>
public sealed class TileGeometryTests
{
    /// <summary>The local index is row-major and starts at the top-left tile.</summary>
    [Fact]
    public void Local_index_is_row_major()
    {
        Assert.Equal(0, TileGeometry.LocalIndex(0, 0));
        Assert.Equal(1, TileGeometry.LocalIndex(1, 0));
        Assert.Equal(31, TileGeometry.LocalIndex(31, 0));
        Assert.Equal(32, TileGeometry.LocalIndex(0, 1));
        Assert.Equal(1023, TileGeometry.LocalIndex(31, 31));
    }

    /// <summary>Every local index round-trips through the coordinate helpers.</summary>
    [Fact]
    public void Local_index_round_trips_for_every_tile()
    {
        Assert.Equal(1024, TileGeometry.TilesPerChunk);

        for (var index = 0; index < TileGeometry.TilesPerChunk; index++)
        {
            var x = TileGeometry.LocalX(index);
            var y = TileGeometry.LocalY(index);

            Assert.InRange(x, 0, 31);
            Assert.InRange(y, 0, 31);
            Assert.Equal(index, TileGeometry.LocalIndex(x, y));
        }
    }

    /// <summary>Chunk edges resolve to the expected local coordinates.</summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(31, 0, 31)]
    [InlineData(0, 31, 992)]
    [InlineData(31, 31, 1023)]
    public void Chunk_edges_resolve_to_expected_indices(int x, int y, int expected)
    {
        Assert.Equal(expected, TileGeometry.LocalIndex(x, y));
        Assert.Equal(x, TileGeometry.LocalX(expected));
        Assert.Equal(y, TileGeometry.LocalY(expected));
    }

    /// <summary>Local coordinates outside the chunk are rejected.</summary>
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(32, 0)]
    [InlineData(0, 32)]
    [InlineData(int.MinValue, 0)]
    [InlineData(0, int.MaxValue)]
    public void Local_index_rejects_out_of_range_coordinates(int x, int y)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TileGeometry.LocalIndex(x, y));
    }

    /// <summary>Local indices outside the chunk are rejected.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(1024)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void Local_coordinates_reject_out_of_range_indices(int localIndex)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TileGeometry.LocalX(localIndex));
        Assert.Throws<ArgumentOutOfRangeException>(() => TileGeometry.LocalY(localIndex));
    }

    /// <summary>A chunk contains exactly its own tiles, including negative coordinates.</summary>
    [Theory]
    [InlineData(0, 0, 0, 0, true)]
    [InlineData(0, 0, 31, 31, true)]
    [InlineData(0, 0, 32, 0, false)]
    [InlineData(0, 0, 0, 32, false)]
    [InlineData(0, 0, -1, 0, false)]
    [InlineData(-1, -1, -32, -32, true)]
    [InlineData(-1, -1, -1, -1, true)]
    [InlineData(-1, -1, 0, 0, false)]
    public void Chunk_contains_its_own_tiles(int chunkX, int chunkY, int tileX, int tileY, bool expected)
    {
        Assert.Equal(
            expected,
            TileGeometry.ChunkContains(new ChunkCoord(chunkX, chunkY), new TilePosition(tileX, tileY))
        );
    }

    /// <summary>A local index converts to the expected global tile, including negative chunks.</summary>
    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(0, 0, 1023, 31, 31)]
    [InlineData(2, 3, 0, 64, 96)]
    [InlineData(2, 3, 1023, 95, 127)]
    [InlineData(-1, -1, 0, -32, -32)]
    [InlineData(-1, -1, 1023, -1, -1)]
    [InlineData(-2, 1, 33, -63, 33)]
    public void Global_tile_uses_chunk_origin(int chunkX, int chunkY, int localIndex, int expectedX, int expectedY)
    {
        Assert.Equal(
            new TilePosition(expectedX, expectedY),
            TileGeometry.GlobalTile(new ChunkCoord(chunkX, chunkY), localIndex)
        );
    }

    /// <summary>Global tile rejects an out-of-range local index.</summary>
    [Fact]
    public void Global_tile_rejects_out_of_range_index()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TileGeometry.GlobalTile(new ChunkCoord(0, 0), 1024));
    }

    /// <summary>Global coordinates convert back to their local index in positive and negative chunks.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 3)]
    [InlineData(-1, -1)]
    [InlineData(-2, 3)]
    [InlineData(7, -9)]
    public void Global_tiles_round_trip_through_local_geometry(int chunkX, int chunkY)
    {
        var chunk = new ChunkCoord(chunkX, chunkY);

        for (var localIndex = 0; localIndex < TileGeometry.TilesPerChunk; localIndex++)
        {
            var global = TileGeometry.GlobalTile(chunk, localIndex);

            Assert.Equal(chunk, TileGeometry.ChunkOf(global));
            Assert.Equal(localIndex, TileGeometry.LocalIndex(global));
            Assert.Equal(TileGeometry.LocalX(localIndex), TileGeometry.LocalX(global));
            Assert.Equal(TileGeometry.LocalY(localIndex), TileGeometry.LocalY(global));
        }
    }

    /// <summary>Local coordinates of a global tile are always inside the chunk, including negative tiles.</summary>
    [Theory]
    [InlineData(-32, -32, 0, 0)]
    [InlineData(-1, -1, 31, 31)]
    [InlineData(-33, -32, 31, 0)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(31, 31, 31, 31)]
    [InlineData(32, 0, 0, 0)]
    public void Global_tiles_map_to_chunk_local_coordinates(int x, int y, int expectedX, int expectedY)
    {
        var position = new TilePosition(x, y);

        Assert.Equal(expectedX, TileGeometry.LocalX(position));
        Assert.Equal(expectedY, TileGeometry.LocalY(position));
        Assert.Equal(TileGeometry.LocalIndex(expectedX, expectedY), TileGeometry.LocalIndex(position));
        Assert.Equal(ChunkCoord.FromTile(position), TileGeometry.ChunkOf(position));
    }

    /// <summary>The coordinate overload agrees with the local-index overload.</summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(31, 31, 1023)]
    [InlineData(4, 9, 292)]
    public void Global_tile_coordinate_overload_agrees(int localX, int localY, int expectedLocalIndex)
    {
        var chunk = new ChunkCoord(-3, 2);
        var expected = TileGeometry.GlobalTile(chunk, expectedLocalIndex);

        Assert.Equal(expected, TileGeometry.GlobalTile(chunk, localX, localY));
        Assert.Equal(expectedLocalIndex, TileGeometry.LocalIndex(expected));
    }

    /// <summary>A chunk origin outside the int range overflows instead of wrapping.</summary>
    [Fact]
    public void Global_tile_overflow_is_an_error()
    {
        const int MaxChunk = (int.MaxValue / TileGeometry.ChunkSizeInTiles) + 1;
        const int MinChunk = (int.MinValue / TileGeometry.ChunkSizeInTiles) - 1;

        Assert.Throws<OverflowException>(() => TileGeometry.GlobalTile(new ChunkCoord(MaxChunk, 0), 0));
        Assert.Throws<OverflowException>(() => TileGeometry.GlobalTile(new ChunkCoord(0, MaxChunk), 0));
        Assert.Throws<OverflowException>(() => TileGeometry.GlobalTile(new ChunkCoord(MinChunk, 0), 0));
        Assert.Throws<OverflowException>(() => TileGeometry.GlobalTile(new ChunkCoord(0, MinChunk), 0));
    }

    /// <summary>The extreme representable chunk still resolves without overflow.</summary>
    [Fact]
    public void Extreme_representable_chunk_resolves()
    {
        var maxChunk = int.MaxValue / TileGeometry.ChunkSizeInTiles;
        var minChunk = int.MinValue / TileGeometry.ChunkSizeInTiles;

        Assert.Equal(
            new TilePosition((maxChunk * TileGeometry.ChunkSizeInTiles) + 31, 31),
            TileGeometry.GlobalTile(new ChunkCoord(maxChunk, 0), TileGeometry.TilesPerChunk - 1)
        );
        Assert.Equal(
            new TilePosition(int.MinValue, int.MinValue),
            TileGeometry.GlobalTile(new ChunkCoord(minChunk, minChunk), 0)
        );
    }
}
