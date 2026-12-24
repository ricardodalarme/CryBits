using CryBits.Core.Ids;
using CryBits.Rendering.Camera;

namespace CryBits.Rendering.DrawLists;

/// <summary>How a sprite is mirrored when it is drawn.</summary>
[Flags]
public enum SpriteFlip
{
    /// <summary>No mirroring.</summary>
    None = 0,

    /// <summary>The sprite is mirrored across its vertical axis.</summary>
    Horizontal = 1,

    /// <summary>The sprite is mirrored across its horizontal axis.</summary>
    Vertical = 2,
}

/// <summary>The horizontal alignment of a text run around its anchor.</summary>
public enum TextAlign
{
    /// <summary>The anchor is the left edge of the run.</summary>
    Left,

    /// <summary>The anchor is the horizontal centre of the run.</summary>
    Center,

    /// <summary>The anchor is the right edge of the run.</summary>
    Right,
}

/// <summary>
/// One instruction a backend executes. A draw list is an ordered sequence of these commands.
/// </summary>
/// <remarks>
/// Commands are immutable records, so a scene can be built once and executed on any backend without a
/// copy or a renderer-specific translation layer. Draw commands carry a render layer and a Y sort
/// value; the scene builder emits them in their final order, and a backend draws them in order.
/// </remarks>
public abstract record DrawCommand;

/// <summary>Draws an asset, optionally from a source rectangle, into a destination rectangle.</summary>
/// <param name="Asset">The asset to draw.</param>
/// <param name="Destination">The destination rectangle in draw-list space.</param>
/// <param name="Source">
/// The source rectangle in asset pixels, or <see langword="null"/> to draw the whole asset.
/// </param>
/// <param name="Layer">The render layer; lower layers are drawn first.</param>
/// <param name="YSort">The Y sort value within the layer; lower values are drawn first.</param>
/// <param name="Tint">The color multiplied into the asset.</param>
/// <param name="Flip">The mirroring applied to the sprite.</param>
public sealed record DrawSprite(
    AssetId Asset,
    RectF Destination,
    RectF? Source,
    int Layer,
    int YSort,
    Rgba Tint,
    SpriteFlip Flip) : DrawCommand
{
    /// <summary>How far it is turned about the middle of its destination, in degrees clockwise.</summary>
    public int Rotation { get; init; }

    /// <summary>Whether the colour is added to what is behind instead of covering it.</summary>
    public bool Additive { get; init; }
}

/// <summary>Fills a rectangle with a solid color.</summary>
/// <param name="Destination">The rectangle to fill, in draw-list space.</param>
/// <param name="Color">The fill color.</param>
/// <param name="Layer">The render layer; lower layers are drawn first.</param>
/// <param name="YSort">The Y sort value within the layer; lower values are drawn first.</param>
public sealed record DrawQuad(
    RectF Destination,
    Rgba Color,
    int Layer,
    int YSort) : DrawCommand
{
    /// <summary>Whether the colour is added to what is behind instead of covering it.</summary>
    public bool Additive { get; init; }
}

/// <summary>Draws a text run with a baked font atlas.</summary>
/// <param name="Font">The font asset identity the atlas was compiled from.</param>
/// <param name="Text">The text to draw.</param>
/// <param name="Position">The anchor position, in draw-list space.</param>
/// <param name="Color">The glyph color.</param>
/// <param name="Layer">The render layer; lower layers are drawn first.</param>
/// <param name="YSort">The Y sort value within the layer; lower values are drawn first.</param>
/// <param name="Align">How the run is aligned around <paramref name="Position"/>.</param>
public sealed record DrawText(
    AssetId Font,
    string Text,
    PointF Position,
    Rgba Color,
    int Layer,
    int YSort,
    TextAlign Align) : DrawCommand;

/// <summary>Draws an asset stretched with nine-slice borders.</summary>
/// <param name="Asset">The asset to draw.</param>
/// <param name="Destination">The stretched destination rectangle in draw-list space.</param>
/// <param name="Border">The fixed border widths, in draw-list units.</param>
/// <param name="Tint">The color multiplied into the asset.</param>
/// <param name="Layer">The render layer; lower layers are drawn first.</param>
/// <param name="YSort">The Y sort value within the layer; lower values are drawn first.</param>
public sealed record DrawNineSlice(
    AssetId Asset,
    RectF Destination,
    Thickness Border,
    Rgba Tint,
    int Layer,
    int YSort) : DrawCommand;

/// <summary>Sets or clears the viewport-pixel scissor rectangle.</summary>
/// <param name="Rect">The clip rectangle in viewport pixels, or <see langword="null"/> to clear it.</param>
public sealed record SetScissor(RectI? Rect) : DrawCommand;

/// <summary>Sets the world-to-screen transform used by every following draw command.</summary>
/// <param name="Camera">The camera view to apply.</param>
public sealed record SetCamera(CameraView Camera) : DrawCommand;
