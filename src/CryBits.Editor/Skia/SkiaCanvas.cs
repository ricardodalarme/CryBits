using CryBits.Rendering.DrawLists;
using SkiaSharp;

namespace CryBits.Editor.Skia;

/// <summary>
/// The <c>SKCanvas</c> implementation of <see cref="ISkiaCanvas"/>.
/// </summary>
/// <remarks>
/// <para>
/// The adapter is a one-to-one translation: save/restore, intersected clip, a filled rectangle, and a
/// tinted image. It never copies pixels, never rasterizes through the CPU, and never reads the canvas
/// back, so all composition stays on the Skia device the Avalonia render loop handed over.
/// </para>
/// <para>
/// A tint is applied as a modulate color filter, which is the Skia equivalent of multiplying every
/// channel including alpha. Mirroring is a canvas transform around the destination rectangle rather
/// than a separate source rectangle, so source coordinates stay in image space.
/// </para>
/// </remarks>
public sealed class SkiaCanvas : ISkiaCanvas
{
    private readonly SKCanvas _canvas;

    /// <summary>Wraps an <c>SKCanvas</c>.</summary>
    /// <param name="canvas">The canvas to draw into.</param>
    /// <exception cref="ArgumentNullException"><paramref name="canvas"/> is <see langword="null"/>.</exception>
    public SkiaCanvas(SKCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);

        _canvas = canvas;
    }

    /// <inheritdoc />
    public void Save() => _canvas.Save();

    /// <inheritdoc />
    public void Restore() => _canvas.Restore();

    /// <inheritdoc />
    public void ClipRect(RectI rect) =>
        _canvas.ClipRect(
            new SKRect(rect.X, rect.Y, rect.Right, rect.Bottom),
            SKClipOperation.Intersect,
            antialias: false
        );

    /// <inheritdoc />
    public void DrawRect(RectF destination, Rgba color, bool additive = false)
    {
        using var paint = new SKPaint
        {
            IsAntialias = false,
            Color = new SKColor(color.R, color.G, color.B, color.A),
            BlendMode = additive ? SKBlendMode.Plus : SKBlendMode.SrcOver,
        };

        _canvas.DrawRect(new SKRect(destination.X, destination.Y, destination.Right, destination.Bottom), paint);
    }

    /// <inheritdoc />
    public void DrawImage(
        ISkiaImageHandle image,
        RectF destination,
        RectF? source,
        Rgba tint,
        SpriteFlip flip,
        bool additive = false,
        int rotation = 0
    )
    {
        ArgumentNullException.ThrowIfNull(image);

        if (image is not SkiaImageHandle handle)
        {
            throw new ArgumentException("The image was not created by this backend.", nameof(image));
        }

        using var paint = new SKPaint
        {
            IsAntialias = false,
            BlendMode = additive ? SKBlendMode.Plus : SKBlendMode.SrcOver,
        };
        if (tint != Rgba.White)
        {
            paint.ColorFilter = SKColorFilter.CreateBlendMode(
                new SKColor(tint.R, tint.G, tint.B, tint.A),
                SKBlendMode.Modulate
            );
        }

        var sourceRect = source is { } rect
            ? new SKRect(rect.X, rect.Y, rect.Right, rect.Bottom)
            : new SKRect(0, 0, handle.Width, handle.Height);

        var flipHorizontal = (flip & SpriteFlip.Horizontal) != 0;
        var flipVertical = (flip & SpriteFlip.Vertical) != 0;

        _canvas.Save();
        if (rotation != 0)
        {
            _canvas.RotateDegrees(
                rotation,
                destination.X + (destination.Width / 2),
                destination.Y + (destination.Height / 2)
            );
        }

        _canvas.Translate(
            destination.X + (flipHorizontal ? destination.Width : 0f),
            destination.Y + (flipVertical ? destination.Height : 0f)
        );
        _canvas.Scale(flipHorizontal ? -1f : 1f, flipVertical ? -1f : 1f);
        _canvas.DrawImage(
            handle.Image,
            sourceRect,
            new SKRect(0, 0, destination.Width, destination.Height),
            new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None),
            paint
        );
        _canvas.Restore();
    }
}
