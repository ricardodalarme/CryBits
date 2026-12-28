using CryBits.Core.Math;

namespace CryBits.Core.Tests.Math;

public sealed class WorldPositionTests
{
    [Fact]
    public void Zero_IsTheOrigin()
    {
        Assert.Equal(0, WorldPosition.Zero.X);
        Assert.Equal(0, WorldPosition.Zero.Y);
        Assert.Equal(new WorldPosition(0, 0), WorldPosition.Zero);
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(3, 4, 3072, 4096)]
    [InlineData(-1, -1, -1024, -1024)]
    [InlineData(-2, 3, -2048, 3072)]
    public void FromTile_ScalesByTileSize(int tileX, int tileY, int expectedX, int expectedY)
    {
        Assert.Equal(new WorldPosition(expectedX, expectedY), WorldPosition.FromTile(new TilePosition(tileX, tileY)));
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1023, 1023, 0, 0)]
    [InlineData(1024, 1024, 1, 1)]
    [InlineData(-1, -1, -1, -1)]
    [InlineData(-1024, -1024, -1, -1)]
    [InlineData(-1025, -1025, -2, -2)]
    [InlineData(int.MaxValue, int.MaxValue, 2_097_151, 2_097_151)]
    [InlineData(int.MinValue, int.MinValue, -2_097_152, -2_097_152)]
    public void ToTile_FloorsNegativeCoordinates(int worldX, int worldY, int expectedX, int expectedY)
    {
        Assert.Equal(new TilePosition(expectedX, expectedY), new WorldPosition(worldX, worldY).ToTile());
    }

    [Fact]
    public void ToTile_MatchesTheContainingTileForEveryCornerOfATile()
    {
        var origin = new TilePosition(-3, -7).ToWorld();
        var lastUnit = WorldUnits.PerTile - 1;

        Assert.Equal(new TilePosition(-3, -7), origin.ToTile());
        Assert.Equal(new TilePosition(-3, -7), origin.Translate(lastUnit, lastUnit).ToTile());
        Assert.Equal(new TilePosition(-2, -6), origin.Translate(WorldUnits.PerTile, WorldUnits.PerTile).ToTile());
    }

    [Fact]
    public void Translate_AddsDeltas()
    {
        var position = new WorldPosition(100, -200);

        Assert.Equal(new WorldPosition(150, -175), position.Translate(50, 25));
    }

    [Fact]
    public void Translate_RejectsOverflow()
    {
        Assert.Throws<OverflowException>(() => new WorldPosition(int.MaxValue, 0).Translate(1, 0));
    }

    [Theory]
    [InlineData(0, 0, 3, 4, 25)]
    [InlineData(0, 0, -3, -4, 25)]
    [InlineData(-1, -2, 2, 2, 25)]
    [InlineData(5, 5, 5, 5, 0)]
    public void DistanceSquared_UsesIntegerMath(int x1, int y1, int x2, int y2, long expected)
    {
        Assert.Equal(expected, new WorldPosition(x1, y1).DistanceSquared(new WorldPosition(x2, y2)));
    }

    [Fact]
    public void DistanceSquared_IsSymmetric_AndSupportsLargeCoordinates()
    {
        var left = new WorldPosition(int.MaxValue, 0);
        var right = WorldPosition.Zero;

        Assert.Equal(4611686014132420609L, left.DistanceSquared(right));
        Assert.Equal(left.DistanceSquared(right), right.DistanceSquared(left));
    }

    [Fact]
    public void DistanceSquared_RejectsOverflow()
    {
        var left = new WorldPosition(int.MinValue, 0);
        var right = new WorldPosition(int.MaxValue, 0);

        Assert.Throws<OverflowException>(() => left.DistanceSquared(right));
    }

    [Theory]
    [InlineData(0, 0, 10, 20, 1, 2, 5, 10)]
    [InlineData(0, 0, 10, 10, 0, 1, 0, 0)]
    [InlineData(0, 0, 10, 10, 1, 1, 10, 10)]
    [InlineData(0, 0, 10, 10, 1, 3, 3, 3)]
    [InlineData(0, 0, 10, 10, 2, 3, 7, 7)]
    [InlineData(-10, -10, 10, 10, 1, 4, -5, -5)]
    [InlineData(0, 0, 20, 20, 2, 1, 40, 40)]
    [InlineData(0, 0, 10, 10, -1, 2, -5, -5)]
    [InlineData(7, -9, 7, -9, 3, 5, 7, -9)]
    [InlineData(0, 0, 10, 10, 3, 2, 15, 15)]
    [InlineData(-10, -10, 10, 10, 1, 2, 0, 0)]
    [InlineData(-10, -10, 10, 10, 3, 4, 5, 5)]
    public void Lerp_InterpolatesWithIntegerRounding(
        int fromX,
        int fromY,
        int toX,
        int toY,
        int numerator,
        int denominator,
        int expectedX,
        int expectedY
    )
    {
        var actual = WorldPosition.Lerp(
            new WorldPosition(fromX, fromY),
            new WorldPosition(toX, toY),
            numerator,
            denominator
        );

        Assert.Equal(new WorldPosition(expectedX, expectedY), actual);
    }

    [Fact]
    public void Lerp_RoundsHalvesAwayFromZero()
    {
        Assert.Equal(new WorldPosition(1, 1), WorldPosition.Lerp(WorldPosition.Zero, new WorldPosition(1, 1), 1, 2));
        Assert.Equal(
            new WorldPosition(-1, -1),
            WorldPosition.Lerp(WorldPosition.Zero, new WorldPosition(-1, -1), 1, 2)
        );
        Assert.Equal(new WorldPosition(2, 2), WorldPosition.Lerp(WorldPosition.Zero, new WorldPosition(3, 3), 1, 2));
        Assert.Equal(
            new WorldPosition(-2, -2),
            WorldPosition.Lerp(WorldPosition.Zero, new WorldPosition(-3, -3), 1, 2)
        );
    }

    [Fact]
    public void Lerp_ResolvesTiesTowardTheTarget()
    {
        // The scaled delta, not the final coordinate, is rounded half away from zero.
        Assert.Equal(
            new WorldPosition(2, 2),
            WorldPosition.Lerp(new WorldPosition(1, 1), new WorldPosition(2, 2), 1, 2)
        );
        Assert.Equal(
            new WorldPosition(-2, -2),
            WorldPosition.Lerp(new WorldPosition(-1, -1), new WorldPosition(-2, -2), 1, 2)
        );
        Assert.Equal(
            new WorldPosition(2, 2),
            WorldPosition.Lerp(new WorldPosition(3, 3), new WorldPosition(2, 2), 1, 2)
        );
        Assert.Equal(
            new WorldPosition(-2, -2),
            WorldPosition.Lerp(new WorldPosition(-3, -3), new WorldPosition(-2, -2), 1, 2)
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Lerp_RejectsNonPositiveDenominator(int denominator)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WorldPosition.Lerp(WorldPosition.Zero, new WorldPosition(1, 1), 1, denominator)
        );
    }

    [Fact]
    public void Lerp_RejectsResultsOutsideTheIntRange()
    {
        Assert.Throws<OverflowException>(() =>
            WorldPosition.Lerp(new WorldPosition(int.MinValue, 0), new WorldPosition(int.MaxValue, 0), 2, 1)
        );
    }
}
