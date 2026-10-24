namespace CryBits.Rendering.DrawLists;

/// <summary>
/// An axis-aligned rectangle in integer pixels.
/// </summary>
/// <remarks>
/// Scissor rectangles are expressed in viewport pixels, not world units, because a backend applies
/// them in device space after the world transform. A <see langword="null"/> scissor means "no clip".
/// </remarks>
/// <param name="X">The left edge in pixels.</param>
/// <param name="Y">The top edge in pixels.</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
public readonly record struct RectI(int X, int Y, int Width, int Height)
{
    /// <summary>The empty pixel rectangle at the origin.</summary>
    public static readonly RectI Empty = new(0, 0, 0, 0);

    /// <summary>The right edge, exclusive.</summary>
    public int Right => X + Width;

    /// <summary>The bottom edge, exclusive.</summary>
    public int Bottom => Y + Height;

    /// <summary>Returns whether the rectangle covers no pixel.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Converts the pixel rectangle to a draw-list rectangle.</summary>
    /// <returns>The equivalent rectangle with the same coordinates.</returns>
    public RectF ToRectF() => new(X, Y, Width, Height);

    /// <summary>Returns the overlap of two rectangles.</summary>
    /// <param name="other">The rectangle to intersect with.</param>
    /// <returns>The overlap, or <see cref="Empty"/> when the rectangles do not intersect.</returns>
    public RectI Intersect(RectI other)
    {
        int left = Math.Max(X, other.X);
        int top = Math.Max(Y, other.Y);
        int right = Math.Min(Right, other.Right);
        int bottom = Math.Min(Bottom, other.Bottom);
        return right <= left || bottom <= top ? Empty : new RectI(left, top, right - left, bottom - top);
    }
}
