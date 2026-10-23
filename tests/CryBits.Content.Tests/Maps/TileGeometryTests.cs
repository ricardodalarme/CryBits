using CryBits.Content.Maps;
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
        Assert.Equal(expected, TileGeometry.ChunkContains(new ChunkCoord(chunkX, chunkY), new TilePosition(tileX, tileY)));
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
        Assert.Equal(new TilePosition(expectedX, expectedY), TileGeometry.GlobalTile(new ChunkCoord(chunkX, chunkY), localIndex));
    }

    /// <summary>Global tile rejects an out-of-range local index.</summary>
    [Fact]
    public void Global_tile_rejects_out_of_range_index()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TileGeometry.GlobalTile(new ChunkCoord(0, 0), 1024));
    }
}
