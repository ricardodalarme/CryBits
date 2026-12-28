using CryBits.Rendering.Assets;
using CryBits.Rendering.DrawLists;

namespace CryBits.Editor.Skia;

/// <summary>A Skia-backed image that a canvas can draw.</summary>
/// <remarks>
/// The handle hides <c>SKImage</c> behind an interface so the draw-list mapping can be tested without a
/// native Skia surface. The real implementation is <see cref="SkiaImageHandle"/>.
/// </remarks>
public interface ISkiaImageHandle : IDisposable
{
    /// <summary>The image width in pixels.</summary>
    int Width { get; }

    /// <summary>The image height in pixels.</summary>
    int Height { get; }
}

/// <summary>Uploads decoded asset images into Skia images.</summary>
public interface ISkiaImageFactory
{
    /// <summary>Uploads one decoded image.</summary>
    /// <param name="image">The decoded pixels.</param>
    /// <returns>The uploaded image, owned by the cache.</returns>
    ISkiaImageHandle Create(AssetImage image);
}

/// <summary>
/// The subset of an <c>SKCanvas</c> a map renderer issues.
/// </summary>
/// <remarks>
/// <para>
/// The interface is deliberately small: save/restore, clip, solid rectangles, and images. Everything a
/// draw list can express maps onto one of these operations, which is why the mapping is testable with a
/// recording canvas and why the real adapter stays a one-to-one translation.
/// </para>
/// <para>
/// Coordinates passed to this interface are already in viewport pixels. The renderer applies the
/// camera transform itself, so a clip is always a screen-space rectangle and never has to undo a
/// world transform.
/// </para>
/// </remarks>
public interface ISkiaCanvas
{
    /// <summary>Saves the current clip and transform.</summary>
    void Save();

    /// <summary>Restores the clip and transform saved last.</summary>
    void Restore();

    /// <summary>Intersects the clip with a viewport-pixel rectangle.</summary>
    /// <param name="rect">The clip rectangle.</param>
    void ClipRect(RectI rect);

    /// <summary>Fills a rectangle.</summary>
    /// <param name="destination">The rectangle in viewport pixels.</param>
    /// <param name="color">The fill color.</param>
    /// <param name="additive">Whether the colour is added to what is behind.</param>
    void DrawRect(RectF destination, Rgba color, bool additive = false);

    /// <summary>Draws an image, optionally from a source rectangle, scaled into a destination.</summary>
    /// <param name="image">The image to draw.</param>
    /// <param name="destination">The destination in viewport pixels.</param>
    /// <param name="source">The source rectangle in image pixels, or <see langword="null"/> for the whole image.</param>
    /// <param name="tint">The color multiplied into the image.</param>
    /// <param name="flip">The mirroring to apply.</param>
    /// <param name="additive">Whether the colour is added to what is behind.</param>
    /// <param name="rotation">Degrees clockwise about the middle of the destination.</param>
    void DrawImage(
        ISkiaImageHandle image,
        RectF destination,
        RectF? source,
        Rgba tint,
        SpriteFlip flip,
        bool additive = false,
        int rotation = 0
    );
}
