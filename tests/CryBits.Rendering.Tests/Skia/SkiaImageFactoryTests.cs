using CryBits.Rendering.Assets;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Skia;
using SkiaSharp;

namespace CryBits.Rendering.Tests.Skia;

/// <summary>The real Skia image upload path, headless through an in-memory surface.</summary>
public sealed class SkiaImageFactoryTests
{
    [Fact]
    public void Create_UploadsRgbaPixels()
    {
        var source = new AssetImage(2, 1, AssetImageFormat.Rgba8888, [255, 0, 0, 255, 0, 0, 255, 255]);
        var factory = new SkiaImageFactory();
        using ISkiaImageHandle image = factory.Create(source);

        Assert.Equal(2, image.Width);
        Assert.Equal(1, image.Height);

        using SKSurface surface = SKSurface.Create(new SKImageInfo(2, 1, SKColorType.Rgba8888, SKAlphaType.Premul))!;
        var canvas = new SkiaCanvas(surface.Canvas);
        canvas.DrawImage(image, new RectF(0, 0, 2, 1), null, Rgba.White, SpriteFlip.None);

        Assert.Equal(SKColors.Red, surface.PeekPixels().GetPixelColor(0, 0));
        Assert.Equal(SKColors.Blue, surface.PeekPixels().GetPixelColor(1, 0));
    }

    [Fact]
    public void Create_ExpandsAlphaOnlyPagesToWhite()
    {
        var source = new AssetImage(2, 1, AssetImageFormat.Alpha8, [255, 128]);
        var factory = new SkiaImageFactory();
        using ISkiaImageHandle image = factory.Create(source);

        using SKSurface surface = SKSurface.Create(new SKImageInfo(2, 1, SKColorType.Rgba8888, SKAlphaType.Premul))!;
        var canvas = new SkiaCanvas(surface.Canvas);
        canvas.DrawImage(image, new RectF(0, 0, 2, 1), null, Rgba.White, SpriteFlip.None);

        SKColor opaque = surface.PeekPixels().GetPixelColor(0, 0);
        Assert.Equal(255, opaque.Red);
        Assert.Equal(255, opaque.Alpha);
    }
}
