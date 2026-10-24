using CryBits.Core.Math;
using CryBits.Presentation.Camera;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Tests.Camera;

/// <summary>Camera following, snapping, and bounds clamping.</summary>
public sealed class RenderCameraTests
{
    [Fact]
    public void SetOrigin_SnapsToThePixelGrid()
    {
        var camera = new RenderCamera(320, 200, worldUnitsPerPixel: 32);

        camera.SetOrigin(new WorldPosition(33, -1));

        Assert.Equal(new WorldPosition(32, -32), camera.Origin);
    }

    [Fact]
    public void RationalZoomSnapsToTheLargestWholePixelStep()
    {
        var camera = new RenderCamera(new CameraView(0, 0, 3, 2, 300, 200));

        camera.SetOrigin(new WorldPosition(5, 5));
        Assert.Equal(new WorldPosition(4, 4), camera.Origin);

        camera.SetOrigin(new WorldPosition(-1, -1));
        Assert.Equal(new WorldPosition(-2, -2), camera.Origin);
    }

    [Fact]
    public void CenterOnPlacesTheTargetInTheMiddleOfTheViewport()
    {
        var camera = new RenderCamera(800, 608, worldUnitsPerPixel: 32);

        camera.CenterOn(new WorldPosition(12800, 9728));

        Assert.Equal(new WorldPosition(0, 0), camera.Origin);
        Assert.Equal(new ScreenPoint(400, 304), camera.View.WorldToScreenPixel(new WorldPosition(12800, 9728)));
    }

    [Fact]
    public void CenterOnOddViewportRoundsTheHalfViewportDown()
    {
        var camera = new RenderCamera(5, 5, worldUnitsPerPixel: 1);

        camera.CenterOn(new WorldPosition(100, 100));

        Assert.Equal(new WorldPosition(98, 98), camera.Origin);
    }

    [Fact]
    public void MoveTowardsStepsWithoutOvershooting()
    {
        var camera = new RenderCamera(320, 200, worldUnitsPerPixel: 32);
        camera.SetOrigin(new WorldPosition(0, 0));

        bool reached = camera.MoveTowards(new WorldPosition(10240, 3200), maxStepUnits: 1024);

        Assert.False(reached);
        Assert.Equal(new WorldPosition(1024, 0), camera.Origin);
    }

    [Fact]
    public void MoveTowardsRoundsTheStepToWholePixels()
    {
        var camera = new RenderCamera(320, 200, worldUnitsPerPixel: 32);
        camera.SetOrigin(new WorldPosition(0, 0));

        camera.MoveTowards(new WorldPosition(10240, 3200), maxStepUnits: 1000);

        // One pixel is 32 world units and the step floors to 31 pixels.
        Assert.Equal(new WorldPosition(992, 0), camera.Origin);
    }

    [Fact]
    public void MoveTowardsReportsArrival()
    {
        var camera = new RenderCamera(320, 200, worldUnitsPerPixel: 32);
        camera.SetOrigin(new WorldPosition(0, 0));

        bool reached = camera.MoveTowards(new WorldPosition(5440, 3200), maxStepUnits: 4096);

        Assert.True(reached);
        Assert.Equal(new WorldPosition(320, 0), camera.Origin);
    }

    [Fact]
    public void ClampToKeepsTheViewportInsideTheWorld()
    {
        var camera = new RenderCamera(320, 200, worldUnitsPerPixel: 32);
        camera.SetOrigin(new WorldPosition(0, 0));

        camera.ClampTo(new WorldBounds(0, 0, 64000, 64000));

        Assert.Equal(new WorldPosition(0, 0), camera.Origin);

        camera.SetOrigin(new WorldPosition(100000, 100000));
        camera.ClampTo(new WorldBounds(0, 0, 64000, 64000));

        Assert.Equal(new WorldPosition(53760, 57600), camera.Origin);
    }

    [Fact]
    public void ClampToPinsToTheLeadingEdgeWhenTheMapIsSmallerThanTheViewport()
    {
        var camera = new RenderCamera(320, 200, worldUnitsPerPixel: 32);
        camera.SetOrigin(new WorldPosition(5000, 5000));

        camera.ClampTo(new WorldBounds(0, 0, 256, 256));

        Assert.Equal(new WorldPosition(0, 0), camera.Origin);
    }

    [Fact]
    public void IsVisibleUsesTheHalfOpenVisibleWorld()
    {
        var camera = new RenderCamera(320, 200, worldUnitsPerPixel: 32);
        camera.SetOrigin(new WorldPosition(0, 0));

        Assert.True(camera.IsVisible(new WorldPosition(0, 0)));
        Assert.True(camera.IsVisible(new WorldPosition(10239, 6399)));
        Assert.False(camera.IsVisible(new WorldPosition(10240, 0)));
        Assert.False(camera.IsVisible(new WorldPosition(0, 6400)));
    }

    [Fact]
    public void ResizeKeepsTheCentreStable()
    {
        var camera = new RenderCamera(320, 200, worldUnitsPerPixel: 32);
        camera.CenterOn(new WorldPosition(10240, 6400));

        camera.Resize(640, 400);

        Assert.Equal(new ScreenPoint(320, 200), camera.View.WorldToScreenPixel(new WorldPosition(10240, 6400)));
    }

    [Fact]
    public void FromCamera2D_CopiesTheTransform()
    {
        var source = new Camera2D(320, 200, unitsPerPixel: 32);
        source.SetOrigin(new WorldPosition(1024, 2048));

        RenderCamera camera = RenderCamera.FromCamera2D(source);

        Assert.Equal(source.Origin, camera.Origin);
        Assert.Equal(1, camera.View.ZoomNumerator);
        Assert.Equal(32, camera.View.ZoomDenominator);
    }

    [Fact]
    public void IntersectViewportReturnsTheVisibleClip()
    {
        var camera = new RenderCamera(320, 200, worldUnitsPerPixel: 32);

        RectI clip = camera.IntersectViewport(new RectI(-10, -10, 40, 40));

        Assert.Equal(new RectI(0, 0, 30, 30), clip);
    }
}
