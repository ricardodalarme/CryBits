using CryBits.Client.Settings;

namespace CryBits.Client.Tests.Game;

public sealed class DisplayTests
{
    [Theory]
    [InlineData(1280, 720, 1, 2)]
    [InlineData(1920, 1080, 2, 3)]
    [InlineData(2560, 1440, 2, 4)]
    [InlineData(800, 500, 1, 1)]
    public void Art_and_interface_use_whole_number_zoom(int width, int height, int ui, int world)
    {
        Assert.Equal(ui, Display.InterfaceScale(width, height));
        Assert.Equal(world, Display.WorldScale(width, height));
    }

    [Theory]
    [InlineData(1280, 720, 1, 1)]
    [InlineData(1280, 720, 2, 2)]
    [InlineData(1920, 1080, 2, 4)]
    [InlineData(1280, 720, 99, 2)]
    public void Interface_scale_preference_multiplies_and_clamps(int width, int height, int preference, int expected) =>
        Assert.Equal(expected, Display.InterfaceScale(width, height, preference));
}
