namespace CryBits.Rendering.DrawLists;

/// <summary>
/// An axis-aligned rectangle in draw-list space.
/// </summary>
/// <remarks>
/// <see cref="Right"/> and <see cref="Bottom"/> are exclusive edges, matching
/// <see cref="CryBits.Core.Math.TileRect"/>. A rectangle with a non-positive width or height covers no
/// area and is skipped by a backend.
/// </remarks>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct RectF(float X, float Y, float Width, float Height)
{
    /// <summary>The empty rectangle at the origin.</summary>
    public static readonly RectF Empty = new(0f, 0f, 0f, 0f);

    /// <summary>The right edge, exclusive.</summary>
    public float Right => X + Width;

    /// <summary>The bottom edge, exclusive.</summary>
    public float Bottom => Y + Height;

    /// <summary>Returns whether the rectangle covers no area.</summary>
    public bool IsEmpty => Width <= 0f || Height <= 0f;

    /// <summary>Creates a rectangle from integer world coordinates.</summary>
    /// <param name="x">The left edge in world units.</param>
    /// <param name="y">The top edge in world units.</param>
    /// <param name="width">The width in world units.</param>
    /// <param name="height">The height in world units.</param>
    /// <returns>The rectangle in draw-list space.</returns>
    public static RectF FromWorld(int x, int y, int width, int height) => new(x, y, width, height);

    /// <summary>Returns whether two rectangles share at least one point.</summary>
    /// <param name="other">The rectangle to test against.</param>
    /// <returns><see langword="true"/> when the rectangles overlap.</returns>
    public bool Intersects(RectF other) =>
        X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;

    /// <summary>Returns the overlap of two rectangles.</summary>
    /// <param name="other">The rectangle to intersect with.</param>
    /// <returns>The overlap, or <see cref="Empty"/> when the rectangles do not intersect.</returns>
    public RectF Intersect(RectF other)
    {
        float left = MathF.Max(X, other.X);
        float top = MathF.Max(Y, other.Y);
        float right = MathF.Min(Right, other.Right);
        float bottom = MathF.Min(Bottom, other.Bottom);
        return right <= left || bottom <= top ? Empty : new RectF(left, top, right - left, bottom - top);
    }

    /// <summary>Returns the rectangle moved by a delta.</summary>
    /// <param name="deltaX">The horizontal delta.</param>
    /// <param name="deltaY">The vertical delta.</param>
    /// <returns>The translated rectangle.</returns>
    public RectF Offset(float deltaX, float deltaY) => new(X + deltaX, Y + deltaY, Width, Height);
}
