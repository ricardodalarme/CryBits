using CryBits.Core.Math;

namespace CryBits.Core.Tests.Math;

public sealed class ChunkCoordTests
{
    [Fact]
    public void SizeConstants_MatchTheWorldUnitContract()
    {
        Assert.Equal(32, ChunkCoord.SizeInTiles);
        Assert.Equal(32 * 1024, ChunkCoord.SizeInWorldUnits);
        Assert.Equal(WorldUnits.TilesPerChunk, ChunkCoord.SizeInTiles);
        Assert.Equal(WorldUnits.ChunkSize, ChunkCoord.SizeInWorldUnits);
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(31, 31, 0, 0)]
    [InlineData(32, 32, 1, 1)]
    [InlineData(-1, -1, -1, -1)]
    [InlineData(-32, -32, -1, -1)]
    [InlineData(-33, -33, -2, -2)]
    [InlineData(63, 64, 1, 2)]
    public void FromTile_UsesFloorDivision(int tileX, int tileY, int expectedX, int expectedY)
    {
        Assert.Equal(new ChunkCoord(expectedX, expectedY), ChunkCoord.FromTile(new TilePosition(tileX, tileY)));
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(2, 3, 64, 96)]
    [InlineData(-1, -1, -32, -32)]
    [InlineData(-2, 4, -64, 128)]
    public void ToTileRect_CoversTheChunk(int chunkX, int chunkY, int expectedX, int expectedY)
    {
        Assert.Equal(new TileRect(expectedX, expectedY, 32, 32), new ChunkCoord(chunkX, chunkY).ToTileRect());
    }

    [Fact]
    public void TileRoundTrip_ContainsEveryTileOfTheChunk()
    {
        for (var tileX = -70; tileX <= 70; tileX++)
        {
            for (var tileY = -70; tileY <= 70; tileY++)
            {
                var tile = new TilePosition(tileX, tileY);
                var chunk = ChunkCoord.FromTile(tile);
                var rect = chunk.ToTileRect();

                Assert.True(rect.Contains(tile));
                Assert.Equal(chunk, ChunkCoord.FromTile(new TilePosition(rect.X, rect.Y)));
            }
        }
    }

    [Fact]
    public void ToString_UsesCommaSeparatedCoordinates()
    {
        Assert.Equal("-2,3", new ChunkCoord(-2, 3).ToString());
    }

    [Fact]
    public void WithExpression_ProducesANewChunk()
    {
        Assert.Equal(new ChunkCoord(5, 3), new ChunkCoord(2, 3) with { X = 5 });
    }
}
