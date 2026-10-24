namespace CryBits.UI.Hud;

/// <summary>
/// An element offset from its anchor, in design units.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Left"/> and <see cref="Top"/> shift a fixed-size element and inset a stretched one.
/// <see cref="Right"/> and <see cref="Bottom"/> are only meaningful for a stretched axis: they are the
/// inset from the parent's opposite edge. The validator warns when an element sets an opposite inset on
/// a fixed axis because the value would otherwise be silently ignored.
/// </para>
/// <para>
/// Values are design units, scaled by the layout engine to the actual viewport; they are never device
/// pixels and never assume a fixed screen size.
/// </para>
/// </remarks>
/// <param name="Left">The inset from the anchored left edge.</param>
/// <param name="Top">The inset from the anchored top edge.</param>
/// <param name="Right">The inset from the parent's right edge, for a stretched axis.</param>
/// <param name="Bottom">The inset from the parent's bottom edge, for a stretched axis.</param>
public readonly record struct HudOffset(int Left, int Top, int Right, int Bottom)
{
    /// <summary>No offset.</summary>
    public static readonly HudOffset Zero = default;

    /// <summary>Creates an offset with only a left and a top inset.</summary>
    /// <param name="left">The left inset.</param>
    /// <param name="top">The top inset.</param>
    /// <returns>The offset.</returns>
    public static HudOffset At(int left, int top) => new(left, top, 0, 0);

    /// <summary>Creates a symmetric inset for a stretched element.</summary>
    /// <param name="horizontal">The left and right inset.</param>
    /// <param name="vertical">The top and bottom inset.</param>
    /// <returns>The offset.</returns>
    public static HudOffset Inset(int horizontal, int vertical) => new(horizontal, vertical, horizontal, vertical);
}

/// <summary>
/// An element size in design units, with independent stretch flags.
/// </summary>
/// <remarks>
/// A stretched axis ignores the corresponding size and fills the parent minus the two offsets. A fixed
/// axis uses the size, so a document is authored against a design surface and then laid out for any
/// window size; an element may mix the two, such as a fixed-height bar that spans the screen width.
/// </remarks>
/// <param name="Width">The width in design units when <paramref name="StretchWidth"/> is false.</param>
/// <param name="Height">The height in design units when <paramref name="StretchHeight"/> is false.</param>
/// <param name="StretchWidth">Whether the width follows the parent.</param>
/// <param name="StretchHeight">Whether the height follows the parent.</param>
public readonly record struct HudSize(
    int Width,
    int Height,
    bool StretchWidth = false,
    bool StretchHeight = false)
{
    /// <summary>A fixed size.</summary>
    /// <param name="width">The width in design units.</param>
    /// <param name="height">The height in design units.</param>
    /// <returns>The size.</returns>
    public static HudSize Fixed(int width, int height) => new(width, height);

    /// <summary>A size that fills its parent.</summary>
    public static readonly HudSize Fill = new(0, 0, StretchWidth: true, StretchHeight: true);
}
