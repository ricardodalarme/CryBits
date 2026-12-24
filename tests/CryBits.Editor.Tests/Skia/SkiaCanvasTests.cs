using CryBits.Rendering.DrawLists;
using CryBits.Editor.Skia;
using SkiaSharp;

namespace CryBits.Editor.Tests.Skia;

/// <summary>Real Skia raster operations, headless through an in-memory surface.</summary>
public sealed class SkiaCanvasTests
{
    [Fact]
    public void DrawRect_FillsTheDestinationWithTheColor()
    {
        using SKSurface surface = Surface(4, 4);
        var canvas = new SkiaCanvas(surface.Canvas);

        canvas.DrawRect(new RectF(0, 0, 2, 2), Rgba.FromRgb(255, 0, 0));

        SKColor inside = Pixel(surface, 0, 0);
        SKColor outside = Pixel(surface, 3, 3);
        Assert.Equal(new SKColor(255, 0, 0, 255), inside);
        Assert.Equal(0, outside.Alpha);
    }

    [Fact]
    public void DrawImage_ScalesAndAppliesTheTint()
    {
        using SKImage image = Image(1, 1, [255, 255, 255, 255]);
        var handle = new SkiaImageHandle(image);
        using SKSurface surface = Surface(4, 4);
        var canvas = new SkiaCanvas(surface.Canvas);

        canvas.DrawImage(handle, new RectF(0, 0, 4, 4), null, Rgba.FromRgb(0, 0, 255), SpriteFlip.None);

        Assert.Equal(new SKColor(0, 0, 255, 255), Pixel(surface, 2, 2));
    }

    [Fact]
    public void DrawImage_HonoursAFlip()
    {
        using SKImage image = Image(2, 1, [255, 0, 0, 255, 0, 0, 255, 255]);
        var handle = new SkiaImageHandle(image);
        using SKSurface surface = Surface(4, 2);
        var canvas = new SkiaCanvas(surface.Canvas);

        canvas.DrawImage(handle, new RectF(0, 0, 4, 2), null, Rgba.White, SpriteFlip.Horizontal);

        Assert.Equal(SKColors.Blue, Pixel(surface, 0, 0));
        Assert.Equal(SKColors.Red, Pixel(surface, 3, 0));
    }

    [Fact]
    public void DrawImage_TurnsAboutTheMiddle()
    {
        using SKImage image = Image(2, 1, [255, 0, 0, 255, 0, 0, 255, 255]);
        var handle = new SkiaImageHandle(image);
        using SKSurface surface = Surface(4, 4);
        var canvas = new SkiaCanvas(surface.Canvas);

        // Lying across the middle, then turned a quarter clockwise: left goes to the top.
        canvas.DrawImage(handle, new RectF(0, 1, 4, 2), null, Rgba.White, SpriteFlip.None, rotation: 90);

        Assert.Equal(SKColors.Red, Pixel(surface, 1, 0));
        Assert.Equal(SKColors.Blue, Pixel(surface, 1, 3));
        Assert.Equal(0, Pixel(surface, 0, 1).Alpha);
    }

    [Fact]
    public void DrawImage_UsesTheSourceRectangle()
    {
        using SKImage image = Image(2, 1, [255, 0, 0, 255, 0, 0, 255, 255]);
        var handle = new SkiaImageHandle(image);
        using SKSurface surface = Surface(2, 2);
        var canvas = new SkiaCanvas(surface.Canvas);

        canvas.DrawImage(handle, new RectF(0, 0, 2, 2), new RectF(1, 0, 1, 1), Rgba.White, SpriteFlip.None);

        Assert.Equal(SKColors.Blue, Pixel(surface, 0, 0));
    }

    [Fact]
    public void ClipRect_ConstrainsFollowingDraws()
    {
        using SKSurface surface = Surface(4, 4);
        var canvas = new SkiaCanvas(surface.Canvas);

        canvas.Save();
        canvas.ClipRect(new RectI(0, 0, 2, 2));
        canvas.DrawRect(new RectF(0, 0, 4, 4), Rgba.FromRgb(255, 0, 0));
        canvas.Restore();

        Assert.Equal(SKColors.Red, Pixel(surface, 1, 1));
        Assert.Equal(0, Pixel(surface, 3, 3).Alpha);
    }

    [Fact]
    public void SaveAndRestore_RestoreTheClip()
    {
        using SKSurface surface = Surface(4, 4);
        var canvas = new SkiaCanvas(surface.Canvas);

        canvas.Save();
        canvas.ClipRect(new RectI(0, 0, 1, 1));
        canvas.Restore();
        canvas.DrawRect(new RectF(3, 3, 1, 1), Rgba.FromRgb(0, 255, 0));

        Assert.Equal(SKColors.Lime, Pixel(surface, 3, 3));
    }

    private static SKSurface Surface(int width, int height) =>
        SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
        ?? throw new InvalidOperationException("Skia could not create a raster surface.");

    private static SKImage Image(int width, int height, byte[] pixels) =>
        SKImage.FromPixelCopy(
            new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul),
            pixels,
            width * 4);

    private static SKColor Pixel(SKSurface surface, int x, int y) => surface.PeekPixels().GetPixelColor(x, y);
}
