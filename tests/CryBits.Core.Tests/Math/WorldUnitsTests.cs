using CryBits.Core.Math;

namespace CryBits.Core.Tests.Math;

public sealed class WorldUnitsTests
{
    [Fact]
    public void PerTile_Is1024WorldUnits()
    {
        Assert.Equal(1024, WorldUnits.PerTile);
    }

    [Fact]
    public void TilesPerChunk_Is32Tiles()
    {
        Assert.Equal(32, WorldUnits.TilesPerChunk);
    }

    [Fact]
    public void ChunkSize_IsTheProductOfTileAndChunkEdge()
    {
        Assert.Equal(32768, WorldUnits.ChunkSize);
        Assert.Equal(WorldUnits.PerTile * WorldUnits.TilesPerChunk, WorldUnits.ChunkSize);
    }
}
