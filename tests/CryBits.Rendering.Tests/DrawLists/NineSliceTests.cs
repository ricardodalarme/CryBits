using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Sprites;

namespace CryBits.Rendering.Tests.DrawLists;

/// <summary>Nine-slice expansion into ordinary sprites.</summary>
public sealed class NineSliceTests
{
    private static readonly AssetId Panel = new(new Guid(3, 0, 0, new byte[8]));

    [Fact]
    public void Expand_ProducesNineSlicesWithFixedBorders()
    {
        var slices = NineSlice.Expand(
            Panel,
            new RectF(10, 20, 100, 80),
            new Thickness(8, 4, 8, 4),
            Rgba.White,
            layer: 2,
            ySort: 3,
            sourceWidth: 32,
            sourceHeight: 16
        );

        Assert.Equal(9, slices.Length);
        Assert.Equal(new RectF(10, 20, 8, 4), slices[0].Destination);
        Assert.Equal(new RectF(18, 20, 84, 4), slices[1].Destination);
        Assert.Equal(new RectF(102, 20, 8, 4), slices[2].Destination);
        Assert.Equal(new RectF(10, 24, 8, 72), slices[3].Destination);
        Assert.Equal(new RectF(18, 24, 84, 72), slices[4].Destination);
        Assert.Equal(new RectF(10, 96, 8, 4), slices[6].Destination);
        Assert.Equal(new RectF(0, 0, 8, 4), slices[0].Source);
        Assert.Equal(new RectF(24, 12, 8, 4), slices[8].Source);
        Assert.All(slices, slice =>
        {
            Assert.Equal(Panel, slice.Asset);
            Assert.Equal(2, slice.Layer);
            Assert.Equal(3, slice.YSort);
        });
    }

    [Fact]
    public void Expand_ClampsBordersWhenDestinationIsSmaller()
    {
        var slices = NineSlice.Expand(
            Panel,
            new RectF(0, 0, 6, 4),
            new Thickness(8, 8, 8, 8),
            Rgba.White,
            layer: 0,
            ySort: 0,
            sourceWidth: 32,
            sourceHeight: 32
        );

        Assert.NotEmpty(slices);
        Assert.All(slices, slice =>
        {
            Assert.True(slice.Destination.Width > 0f);
            Assert.True(slice.Destination.Height > 0f);
            Assert.True(slice.Destination.Right <= 6f);
            Assert.True(slice.Destination.Bottom <= 4f);
        });
    }

    [Fact]
    public void Expand_EmptyDestinationProducesNothing()
    {
        var slices = NineSlice.Expand(
            Panel,
            RectF.Empty,
            Thickness.Uniform(4),
            Rgba.White,
            layer: 0,
            ySort: 0,
            sourceWidth: 16,
            sourceHeight: 16
        );

        Assert.Empty(slices);
    }

    [Fact]
    public void Expand_ZeroBordersCollapseToTheCenterSlice()
    {
        var slices = NineSlice.Expand(
            Panel,
            new RectF(0, 0, 10, 10),
            Thickness.Zero,
            Rgba.White,
            layer: 0,
            ySort: 0,
            sourceWidth: 16,
            sourceHeight: 16
        );

        Assert.Single(slices);
        Assert.Equal(new RectF(0, 0, 10, 10), slices[0].Destination);
        Assert.Equal(new RectF(0, 0, 16, 16), slices[0].Source);
    }
}
