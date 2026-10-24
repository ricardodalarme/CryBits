using CryBits.Core.Math;
using CryBits.Presentation.Camera;

namespace CryBits.Client.Tests.Replication;

/// <summary>Integer camera transforms, following, and pixel snapping.</summary>
public sealed class Camera2DTests
{
    [Fact]
    public void WorldToScreen_SubtractsTheOrigin()
    {
        var camera = new Camera2D(320, 240);
        camera.SetOrigin(new WorldPosition(1024, 2048));

        Assert.Equal(new ScreenPoint(0, 0), camera.WorldToScreen(new WorldPosition(1024, 2048)));
        Assert.Equal(new ScreenPoint(100, 50), camera.WorldToScreen(new WorldPosition(1124, 2098)));
    }

    [Fact]
    public void WorldToScreen_ScalesByUnitsPerPixel()
    {
        var camera = new Camera2D(320, 240, unitsPerPixel: 4);
        camera.SetOrigin(new WorldPosition(0, 0));

        Assert.Equal(new ScreenPoint(3, 2), camera.WorldToScreen(new WorldPosition(12, 8)));
        Assert.Equal(new WorldPosition(12, 8), camera.ScreenToWorld(new ScreenPoint(3, 2)));
    }

    [Fact]
    public void ScreenToWorld_FloorDividesNegativeCoordinates()
    {
        var camera = new Camera2D(320, 240, unitsPerPixel: 4);
        camera.SetOrigin(new WorldPosition(0, 0));

        Assert.Equal(new ScreenPoint(-1, -1), camera.WorldToScreen(new WorldPosition(-1, -1)));
        Assert.Equal(new ScreenPoint(-1, -1), camera.WorldToScreen(new WorldPosition(-4, -4)));
    }

    [Fact]
    public void Transforms_RoundTripToTheSnappedWorldPosition()
    {
        var camera = new Camera2D(320, 240, unitsPerPixel: 5);
        camera.SetOrigin(new WorldPosition(-37, 91));

        for (var x = -100; x <= 100; x += 17)
        {
            for (var y = -100; y <= 100; y += 23)
            {
                var world = new WorldPosition(x, y);
                Assert.Equal(
                    camera.SnapToPixel(world),
                    camera.ScreenToWorld(camera.WorldToScreen(world)));
            }
        }
    }

    [Fact]
    public void SnapToPixel_AlignsNegativeCoordinatesDown()
    {
        var camera = new Camera2D(320, 240, unitsPerPixel: 4);

        Assert.Equal(new WorldPosition(0, 0), camera.SnapToPixel(new WorldPosition(3, 3)));
        Assert.Equal(new WorldPosition(-4, -4), camera.SnapToPixel(new WorldPosition(-1, -1)));
        Assert.Equal(new WorldPosition(-8, -8), camera.SnapToPixel(new WorldPosition(-5, -5)));
    }

    [Fact]
    public void CenterOn_CentresTheViewport()
    {
        var camera = new Camera2D(320, 240);

        camera.CenterOn(new WorldPosition(1600, 1200));

        Assert.Equal(new WorldPosition(1440, 1080), camera.Origin);
        Assert.Equal(new ScreenPoint(160, 120), camera.WorldToScreen(new WorldPosition(1600, 1200)));
    }

    [Fact]
    public void CenterOn_AnOddViewport_RoundsDownToThePixelGrid()
    {
        var camera = new Camera2D(321, 241);

        camera.CenterOn(new WorldPosition(1000, 1000));

        Assert.Equal(new WorldPosition(840, 880), camera.Origin);
    }

    [Fact]
    public void MoveTowards_StepsWithoutOvershooting()
    {
        var camera = new Camera2D(320, 240);

        bool arrived = camera.MoveTowards(new WorldPosition(1600, 1200), 100);

        Assert.False(arrived);
        Assert.Equal(new WorldPosition(100, 100), camera.Origin);

        arrived = camera.MoveTowards(new WorldPosition(1600, 1200), 100_000);

        Assert.True(arrived);
        Assert.Equal(new WorldPosition(1440, 1080), camera.Origin);
    }

    [Fact]
    public void MoveTowards_RoundsTheStepToWholePixels()
    {
        var camera = new Camera2D(320, 240, unitsPerPixel: 4);

        camera.MoveTowards(new WorldPosition(4000, 4000), 10);

        Assert.Equal(new WorldPosition(8, 8), camera.Origin);
    }

    [Fact]
    public void ClampTo_KeepsTheViewportInsideTheBounds()
    {
        var camera = new Camera2D(320, 240);
        var bounds = new WorldBounds(0, 0, 640, 480);

        camera.SetOrigin(new WorldPosition(10_000, 10_000));
        camera.ClampTo(bounds);
        Assert.Equal(new WorldPosition(320, 240), camera.Origin);

        camera.SetOrigin(new WorldPosition(-500, -500));
        camera.ClampTo(bounds);
        Assert.Equal(new WorldPosition(0, 0), camera.Origin);
    }

    [Fact]
    public void ClampTo_AViewportLargerThanTheBounds_PinsToTheLeadingEdge()
    {
        var camera = new Camera2D(320, 240);
        var bounds = new WorldBounds(64, 64, 200, 100);

        camera.SetOrigin(new WorldPosition(500, 500));
        camera.ClampTo(bounds);

        Assert.Equal(new WorldPosition(64, 64), camera.Origin);
    }

    [Fact]
    public void ClampTo_EmptyBounds_Throws()
    {
        var camera = new Camera2D(320, 240);

        Assert.Throws<ArgumentOutOfRangeException>(() => camera.ClampTo(new WorldBounds(0, 0, 0, 10)));
    }

    [Fact]
    public void IsVisible_RespectsTheViewport()
    {
        var camera = new Camera2D(320, 240);
        camera.SetOrigin(new WorldPosition(1000, 1000));

        Assert.True(camera.IsVisible(new WorldPosition(1000, 1000)));
        Assert.True(camera.IsVisible(new WorldPosition(1319, 1239)));
        Assert.False(camera.IsVisible(new WorldPosition(999, 1000)));
        Assert.False(camera.IsVisible(new WorldPosition(1320, 1000)));
    }

    [Fact]
    public void Constructor_RejectsNonPositiveDimensions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Camera2D(0, 240));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Camera2D(320, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Camera2D(320, 240, 0));
    }
}
