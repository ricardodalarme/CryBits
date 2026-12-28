using CryBits.Core.Math;

namespace CryBits.Core.Tests.Math;

public sealed class DirectionTests
{
    [Theory]
    [InlineData(Direction.None, 0, 0)]
    [InlineData(Direction.Up, 0, -1)]
    [InlineData(Direction.Right, 1, 0)]
    [InlineData(Direction.Down, 0, 1)]
    [InlineData(Direction.Left, -1, 0)]
    public void Delta_ReturnsTheCardinalStep(Direction direction, int expectedX, int expectedY)
    {
        Assert.Equal(new TilePosition(expectedX, expectedY), direction.Delta());
    }

    [Theory]
    [InlineData(Direction.Up, true)]
    [InlineData(Direction.Right, true)]
    [InlineData(Direction.Down, true)]
    [InlineData(Direction.Left, true)]
    [InlineData(Direction.None, false)]
    [InlineData((Direction)99, false)]
    public void IsCardinal_AcceptsOnlyTheFourCardinals(Direction direction, bool expected)
    {
        Assert.Equal(expected, direction.IsCardinal());
    }

    [Fact]
    public void Delta_StepsToTheNeighbouringTile()
    {
        var origin = new TilePosition(4, 4);

        Assert.Equal(new TilePosition(4, 3), origin + Direction.Up.Delta());
        Assert.Equal(new TilePosition(5, 4), origin + Direction.Right.Delta());
        Assert.Equal(new TilePosition(4, 5), origin + Direction.Down.Delta());
        Assert.Equal(new TilePosition(3, 4), origin + Direction.Left.Delta());
    }

    [Fact]
    public void UnknownValues_BehaveLikeNone()
    {
        var unknown = (Direction)99;

        Assert.Equal(TilePosition.Zero, unknown.Delta());
        Assert.False(unknown.IsCardinal());
    }

    [Fact]
    public void EnumValues_MatchTheWireContract()
    {
        Assert.Equal(0, (int)Direction.None);
        Assert.Equal(1, (int)Direction.Up);
        Assert.Equal(2, (int)Direction.Right);
        Assert.Equal(3, (int)Direction.Down);
        Assert.Equal(4, (int)Direction.Left);
    }
}
