using CryBits.Core.Math;
using CryBits.Editors.Rendering;
using Xunit;

namespace CryBits.Editors.Tests;

public sealed class TileSizeTests
{
    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(48)]
    public void Neighbouring_tiles_leave_no_gap_at_any_zoom(int tileSize)
    {
        var viewport = new MapViewport(640, 480, new TileRect(0, 0, 100, 100));
        viewport.SetTileSize(tileSize);

        for (var zoom = 0; zoom < MapViewport.ZoomStepCount; zoom++)
        {
            viewport.SetZoom(zoom, 200, 100);
            viewport.PanByScreen(-7, -11);

            var here = viewport.TileToScreenPixel(new TilePosition(3, 3));
            var next = viewport.TileToScreenPixel(new TilePosition(4, 4));
            Assert.Equal(tileSize * viewport.Zoom, next.X - here.X);
            Assert.Equal(tileSize * viewport.Zoom, next.Y - here.Y);
        }
    }

    [Fact]
    public void ZoomingOutPastTheSmallestStep_ShowsTheWholeMap()
    {
        var viewport = new MapViewport(640, 480, new TileRect(0, 0, 100, 50));

        Assert.True(viewport.ZoomBy(-1, 0, 0));

        Assert.True(viewport.IsFitted);
        Assert.Equal(new TilePosition(99, 49), viewport.ScreenToTile(639, 319));
        Assert.True(viewport.ZoomBy(1, 0, 0));
        Assert.False(viewport.IsFitted);
    }
}
