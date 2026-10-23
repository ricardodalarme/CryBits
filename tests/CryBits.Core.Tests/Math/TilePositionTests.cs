using CryBits.Core.Math;
using System.Globalization;

namespace CryBits.Core.Tests.Math;

public sealed class TilePositionTests
{
    [Fact]
    public void Zero_IsTheOrigin()
    {
        Assert.Equal(0, TilePosition.Zero.X);
        Assert.Equal(0, TilePosition.Zero.Y);
        Assert.Equal(new TilePosition(0, 0), TilePosition.Zero);
    }

    [Theory]
    [InlineData(2, 3, 4, -5, 6, -2)]
    [InlineData(-2, -3, -4, 5, -6, 2)]
    public void Translate_AddsDeltas(int x, int y, int deltaX, int deltaY, int expectedX, int expectedY)
    {
        Assert.Equal(new TilePosition(expectedX, expectedY), new TilePosition(x, y).Translate(deltaX, deltaY));
    }

    [Fact]
    public void Operators_AddAndSubtractComponentWise()
    {
        var left = new TilePosition(3, -4);
        var right = new TilePosition(-1, 6);

        Assert.Equal(new TilePosition(2, 2), left + right);
        Assert.Equal(new TilePosition(4, -10), left - right);
    }

    [Fact]
    public void Arithmetic_RejectsOverflow()
    {
        Assert.Throws<OverflowException>(() => new TilePosition(int.MaxValue, 0).Translate(1, 0));
        Assert.Throws<OverflowException>(() => new TilePosition(int.MinValue, 0) - new TilePosition(1, 0));
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1, 1, 1024, 1024)]
    [InlineData(3, 4, 3072, 4096)]
    [InlineData(-1, -1, -1024, -1024)]
    [InlineData(-3, 2, -3072, 2048)]
    public void ToWorld_ScalesByTileSize(int x, int y, int expectedX, int expectedY)
    {
        Assert.Equal(new WorldPosition(expectedX, expectedY), new TilePosition(x, y).ToWorld());
    }

    [Theory]
    [InlineData(0, 0, 512, 512)]
    [InlineData(1, 1, 1536, 1536)]
    [InlineData(-1, -1, -512, -512)]
    [InlineData(-2, 0, -1536, 512)]
    public void ToWorldCenter_OffsetsByHalfATile(int x, int y, int expectedX, int expectedY)
    {
        Assert.Equal(new WorldPosition(expectedX, expectedY), new TilePosition(x, y).ToWorldCenter());
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1023, 1023, 0, 0)]
    [InlineData(1024, 1024, 1, 1)]
    [InlineData(-1, -1, -1, -1)]
    [InlineData(-1024, -1024, -1, -1)]
    [InlineData(-1025, -1025, -2, -2)]
    public void FromWorld_FloorsNegativeCoordinates(int worldX, int worldY, int expectedX, int expectedY)
    {
        var tile = TilePosition.FromWorld(new WorldPosition(worldX, worldY));

        Assert.Equal(new TilePosition(expectedX, expectedY), tile);
    }

    [Fact]
    public void WorldConversions_RoundTripAcrossNegativeAndPositiveTiles()
    {
        for (var x = -5; x <= 5; x++)
        {
            for (var y = -5; y <= 5; y++)
            {
                var tile = new TilePosition(x, y);

                Assert.Equal(tile, TilePosition.FromWorld(tile.ToWorld()));
                Assert.Equal(tile, TilePosition.FromWorld(tile.ToWorldCenter()));
            }
        }
    }

    [Fact]
    public void Deconstruct_ExposesComponents()
    {
        var (x, y) = new TilePosition(2, -3);

        Assert.Equal(2, x);
        Assert.Equal(-3, y);
    }

    [Fact]
    public void ToString_UsesCommaSeparatedCoordinates()
    {
        Assert.Equal("2,-3", new TilePosition(2, -3).ToString());
    }

    [Fact]
    public void ToString_UsesInvariantCultureEvenWhenTheCurrentCultureDiffers()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "~";
            CultureInfo.CurrentCulture = culture;

            Assert.Equal("2,-3", new TilePosition(2, -3).ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void WithExpression_ProducesANewPosition()
    {
        var tile = new TilePosition(2, 3);

        Assert.Equal(new TilePosition(5, 3), tile with { X = 5 });
        Assert.Equal(tile, tile with { });
    }
}
