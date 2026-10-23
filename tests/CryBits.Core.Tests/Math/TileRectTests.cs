using CryBits.Core.Math;
using System.Globalization;

namespace CryBits.Core.Tests.Math;

public sealed class TileRectTests
{
    [Fact]
    public void Zero_IsEmpty()
    {
        Assert.True(TileRect.Zero.IsEmpty);
        Assert.Equal(0, TileRect.Zero.Width);
        Assert.Equal(0, TileRect.Zero.Height);
    }

    [Fact]
    public void RightAndBottom_AreExclusiveEdges()
    {
        var rect = new TileRect(2, 3, 4, 5);

        Assert.Equal(6, rect.Right);
        Assert.Equal(8, rect.Bottom);
    }

    [Fact]
    public void RightAndBottom_RejectOverflowInsteadOfWrapping()
    {
        var rect = new TileRect(int.MaxValue, int.MaxValue, 5, 5);

        Assert.Equal(5, rect.Width);
        Assert.Throws<OverflowException>(() => rect.Right);
        Assert.Throws<OverflowException>(() => rect.Bottom);
    }

    [Fact]
    public void Contains_HandlesRectanglesWhoseExclusiveEdgeOverflows()
    {
        var rect = new TileRect(int.MaxValue - 2, int.MaxValue - 2, 5, 5);

        Assert.False(rect.IsEmpty);
        Assert.True(rect.Contains(new TilePosition(int.MaxValue - 2, int.MaxValue - 2)));
        Assert.True(rect.Contains(new TilePosition(int.MaxValue, int.MaxValue)));
        Assert.False(rect.Contains(new TilePosition(int.MaxValue - 3, int.MaxValue - 3)));
    }

    [Fact]
    public void Intersects_IsTrueForASelfIntersectionWhenTheExclusiveEdgeOverflows()
    {
        var rect = new TileRect(int.MaxValue - 2, int.MaxValue - 2, 5, 5);

        Assert.True(rect.Intersects(rect));
        Assert.True(rect.Intersects(new TileRect(int.MaxValue, int.MaxValue, 1, 1)));
        Assert.False(rect.Intersects(new TileRect(int.MaxValue - 3, 0, 1, 1)));
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1, 1, -1, 1)]
    [InlineData(1, 1, 1, -1)]
    public void NonPositiveExtent_IsEmpty(int x, int y, int width, int height)
    {
        Assert.True(new TileRect(x, y, width, height).IsEmpty);
    }

    [Theory]
    [InlineData(2, 3, true)]
    [InlineData(5, 7, true)]
    [InlineData(6, 7, false)]
    [InlineData(1, 3, false)]
    [InlineData(2, 8, false)]
    [InlineData(2, 2, false)]
    public void Contains_UsesHalfOpenBounds(int x, int y, bool expected)
    {
        var rect = new TileRect(2, 3, 4, 5);

        Assert.Equal(expected, rect.Contains(new TilePosition(x, y)));
    }

    [Fact]
    public void Contains_SupportsNegativeCoordinates()
    {
        var rect = new TileRect(-4, -4, 2, 2);

        Assert.True(rect.Contains(new TilePosition(-4, -4)));
        Assert.True(rect.Contains(new TilePosition(-3, -3)));
        Assert.False(rect.Contains(new TilePosition(-2, -4)));
        Assert.False(rect.Contains(new TilePosition(-4, -2)));
    }

    [Fact]
    public void Contains_IsFalseForEveryTileWhenEmpty()
    {
        var rect = new TileRect(2, 3, 0, 5);

        Assert.False(rect.Contains(new TilePosition(2, 3)));
        Assert.False(TileRect.Zero.Contains(TilePosition.Zero));
    }

    [Theory]
    [InlineData(0, 0, 2, 2, 1, 1, 2, 2, true)]
    [InlineData(0, 0, 2, 2, 2, 0, 2, 2, false)]
    [InlineData(0, 0, 2, 2, 0, 2, 2, 2, false)]
    [InlineData(0, 0, 2, 2, -2, 0, 2, 2, false)]
    [InlineData(0, 0, 2, 2, 0, -2, 2, 2, false)]
    [InlineData(0, 0, 4, 4, 1, 1, 1, 1, true)]
    [InlineData(1, 1, 1, 1, 0, 0, 4, 4, true)]
    [InlineData(-3, -3, 2, 2, -2, -2, 2, 2, true)]
    [InlineData(-3, -3, 2, 2, -1, -1, 2, 2, false)]
    public void Intersects_RequiresSharedTilesNotJustSharedEdges(
        int x1,
        int y1,
        int width1,
        int height1,
        int x2,
        int y2,
        int width2,
        int height2,
        bool expected)
    {
        var first = new TileRect(x1, y1, width1, height1);
        var second = new TileRect(x2, y2, width2, height2);

        Assert.Equal(expected, first.Intersects(second));
        Assert.Equal(expected, second.Intersects(first));
    }

    [Fact]
    public void Intersects_IsFalseWhenEitherRectangleIsEmpty()
    {
        var rect = new TileRect(0, 0, 4, 4);

        Assert.False(rect.Intersects(TileRect.Zero));
        Assert.False(TileRect.Zero.Intersects(rect));
        Assert.False(rect.Intersects(new TileRect(1, 1, -1, 2)));
    }

    [Fact]
    public void FromChunks_CoversASingleChunk()
    {
        Assert.Equal(new TileRect(0, 0, 32, 32), TileRect.FromChunks(new ChunkCoord(0, 0), new ChunkCoord(0, 0)));
    }

    [Fact]
    public void FromChunks_CoversAnInclusiveRange()
    {
        Assert.Equal(new TileRect(-32, -32, 64, 64), TileRect.FromChunks(new ChunkCoord(-1, -1), new ChunkCoord(0, 0)));
        Assert.Equal(new TileRect(32, 64, 96, 32), TileRect.FromChunks(new ChunkCoord(1, 2), new ChunkCoord(3, 2)));
    }

    [Fact]
    public void FromChunks_RejectsAnInvertedRange()
    {
        Assert.Throws<ArgumentException>(
            () => TileRect.FromChunks(new ChunkCoord(1, 0), new ChunkCoord(0, 0)));
        Assert.Throws<ArgumentException>(
            () => TileRect.FromChunks(new ChunkCoord(0, 1), new ChunkCoord(0, 0)));
    }

    [Fact]
    public void FromChunks_RejectsRangesWhoseExclusiveEdgeOverflows()
    {
        // The origin (2_147_483_616) and the width (32) each fit in an int, but their sum does not.
        var chunk = new ChunkCoord(int.MaxValue / ChunkCoord.SizeInTiles, 0);

        Assert.Throws<OverflowException>(() => TileRect.FromChunks(chunk, chunk));
    }

    [Fact]
    public void FromChunks_RejectsOriginsOutsideTheIntRange()
    {
        var chunk = new ChunkCoord(int.MaxValue, int.MaxValue);

        Assert.Throws<OverflowException>(() => TileRect.FromChunks(chunk, chunk));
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

            Assert.Equal("-2,3,4,5", new TileRect(-2, 3, 4, 5).ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ToString_UsesCommaSeparatedComponents()
    {
        Assert.Equal("2,-3,4,5", new TileRect(2, -3, 4, 5).ToString());
    }

    [Fact]
    public void WithExpression_ProducesANewRect()
    {
        var rect = new TileRect(1, 2, 3, 4);

        Assert.Equal(new TileRect(10, 2, 3, 4), rect with { X = 10 });
        Assert.Equal(rect, rect with { });
    }
}
