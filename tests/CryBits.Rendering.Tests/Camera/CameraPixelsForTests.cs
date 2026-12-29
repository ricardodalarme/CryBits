using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Tests.Camera;

public sealed class CameraPixelsForTests
{
    [Theory]
    [InlineData(64, 3200, 102400)]
    [InlineData(64, 1, 32)]
    public void A_distance_is_measured_in_screen_pixels_at_any_zoom_ratio(int expected, int numerator, int denominator)
    {
        var camera = new CameraView(0, 0, numerator, denominator, 800, 600);

        Assert.Equal(expected, camera.PixelsFor(WorldUnits.PerTile * 2));
    }
}
