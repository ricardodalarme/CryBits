using CryBits.Rendering.Assets;
using CryBits.Rendering.MonoGame;

namespace CryBits.Rendering.Tests.MonoGame;

/// <summary>Upload byte conversion, verified without a graphics device.</summary>
public sealed class MonoGameTextureFactoryTests
{
    [Fact]
    public void ToColorBytes_PremultipliesStraightRgba()
    {
        var image = new AssetImage(1, 1, AssetImageFormat.Rgba8888, [128, 255, 255, 128]);

        byte[] bytes = MonoGameTextureFactory.ToColorBytes(image);

        Assert.Equal(new byte[] { 64, 128, 128, 128 }, bytes);
    }

    [Fact]
    public void ToColorBytes_LeavesOpaquePixelsUnchanged()
    {
        var image = new AssetImage(1, 1, AssetImageFormat.Rgba8888, [10, 20, 30, 255]);

        Assert.Equal(new byte[] { 10, 20, 30, 255 }, MonoGameTextureFactory.ToColorBytes(image));
    }

    [Fact]
    public void ToColorBytes_ExpandsAlphaOnlyPagesToPremultipliedWhite()
    {
        var image = new AssetImage(2, 1, AssetImageFormat.Alpha8, [255, 128]);

        byte[] bytes = MonoGameTextureFactory.ToColorBytes(image);

        Assert.Equal(new byte[] { 255, 255, 255, 255, 128, 128, 128, 128 }, bytes);
    }
}
