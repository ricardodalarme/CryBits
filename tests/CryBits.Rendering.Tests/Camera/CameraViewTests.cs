using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Tests.Camera;

/// <summary>World/screen transforms at integer pixel boundaries.</summary>
public sealed class CameraViewTests
{
    [Theory]
    [InlineData(-500, -500, 0, 0)]
    [InlineData(4000, 3000, 4000, 3000)]
    [InlineData(99999, 99999, 14400, 12000)]
    public void A_view_kept_inside_a_larger_map_stops_at_its_edges(int x, int y, int keptX, int keptY)
    {
        // 800 by 608 pixels at 32 units each see 25600 by 19456 units.
        var view = new CameraView(x, y, 1, 32, 800, 608);

        var kept = view.KeptInside(new WorldBounds(0, 0, 40000, 31456), 32);

        Assert.Equal(new WorldPosition(keptX, keptY), kept.Origin);
    }

    [Fact]
    public void A_map_smaller_than_the_view_on_one_axis_is_centred_on_that_axis()
    {
        var view = new CameraView(700, 700, 1, 32, 800, 608);

        var kept = view.KeptInside(new WorldBounds(0, 0, 12800, 30000), 32);

        Assert.Equal(new WorldPosition(-6400, 700), kept.Origin);
    }

    [Fact]
    public void A_shake_moves_a_centred_map_and_never_passes_the_edge_of_a_larger_one()
    {
        var view = new CameraView(0, 700, 1, 32, 800, 608);

        var kept = view.KeptInside(new WorldBounds(0, 0, 40000, 12800), 32, new WorldPosition(-64, 64));

        Assert.Equal(new WorldPosition(0, -3328 + 64), kept.Origin);
    }

    [Fact]
    public void DefaultZoomMapsOnePixelToThirtyTwoWorldUnits()
    {
        var view = new CameraView(0, 0, 1, 32, 800, 608);

        Assert.Equal(new PointF(32, 64), view.WorldToScreen(new WorldPosition(1024, 2048)));
        Assert.Equal(new ScreenPoint(1, 2), view.WorldToScreenPixel(new WorldPosition(32, 64)));
    }

    [Fact]
    public void NegativeWorldCoordinatesFloorTowardsNegativeInfinity()
    {
        var view = new CameraView(0, 0, 1, 32, 800, 608);

        Assert.Equal(new ScreenPoint(-1, -1), view.WorldToScreenPixel(new WorldPosition(-1, -1)));
        Assert.Equal(new ScreenPoint(-2, -3), view.WorldToScreenPixel(new WorldPosition(-33, -65)));
    }

    [Fact]
    public void ScreenToWorldReturnsTheTopLeftWorldUnitOfThePixel()
    {
        var view = new CameraView(640, 128, 1, 32, 800, 608);

        Assert.Equal(new WorldPosition(672, 192), view.ScreenToWorld(new ScreenPoint(1, 2)));
        Assert.Equal(new WorldPosition(-640, -128), view.ScreenToWorld(new ScreenPoint(-40, -8)));
    }

    [Fact]
    public void WorldToScreenPixelAndBackSnapsToThePixelGrid()
    {
        var view = new CameraView(0, 0, 1, 32, 800, 608);

        WorldPosition world = new(-1, 1025);
        WorldPosition roundTrip = view.ScreenToWorld(view.WorldToScreenPixel(world));

        Assert.Equal(new WorldPosition(-32, 1024), roundTrip);
    }

    [Fact]
    public void RationalZoomMapsHalfOpenPixelBoundaries()
    {
        var view = new CameraView(0, 0, 3, 2, 300, 200);

        Assert.Equal(new ScreenPoint(0, 0), view.WorldToScreenPixel(new WorldPosition(0, 0)));
        Assert.Equal(new ScreenPoint(1, 1), view.WorldToScreenPixel(new WorldPosition(1, 1)));
        Assert.Equal(new ScreenPoint(3, 3), view.WorldToScreenPixel(new WorldPosition(2, 2)));
        Assert.Equal(new ScreenPoint(-3, -2), view.WorldToScreenPixel(new WorldPosition(-2, -1)));
        Assert.Equal(1.5f, view.Scale);
    }

    [Fact]
    public void VisibleWorldIsTheCeilingOfTheViewportInWorldUnits()
    {
        var view = new CameraView(1024, 512, 1, 32, 800, 608);

        WorldBounds visible = view.VisibleWorld;

        Assert.Equal(1024, visible.X);
        Assert.Equal(512, visible.Y);
        Assert.Equal(25600, visible.Width);
        Assert.Equal(19456, visible.Height);
    }

    [Fact]
    public void FractionalScaleVisibleWorldCoversEveryPixel()
    {
        var view = new CameraView(0, 0, 3, 2, 3, 3);

        WorldBounds visible = view.VisibleWorld;

        Assert.Equal(2, visible.Width);
        Assert.Equal(2, visible.Height);
    }

    [Fact]
    public void FromCamera2D_PreservesTheIntegerTransform()
    {
        var camera = new Camera2D(640, 480, unitsPerPixel: 4);
        camera.SetOrigin(new WorldPosition(64, 128));

        CameraView view = CameraView.FromCamera2D(camera);

        Assert.Equal(camera.Origin.X, view.OriginX);
        Assert.Equal(camera.Origin.Y, view.OriginY);
        Assert.Equal(1, view.ZoomNumerator);
        Assert.Equal(4, view.ZoomDenominator);
        Assert.Equal(640, view.ViewportWidth);
        Assert.Equal(480, view.ViewportHeight);
    }

    [Fact]
    public void InvalidViewportOrZoomIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CameraView(0, 0, 0, 32, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CameraView(0, 0, 1, 0, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CameraView(0, 0, 1, 32, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CameraView(0, 0, 1, 32, 1, 0));
    }

    [Fact]
    public void WorldToScreenRectangleScalesPositionAndSize()
    {
        var view = new CameraView(0, 0, 1, 32, 800, 608);

        RectF screen = view.WorldToScreen(new RectF(1024, 2048, 512, 256));

        Assert.Equal(new RectF(32, 64, 16, 8), screen);
    }
}
