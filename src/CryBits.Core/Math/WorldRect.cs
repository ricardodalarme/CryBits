namespace CryBits.Core.Math;

/// <summary>
/// An axis-aligned rectangle of world units that need not align to the tile grid.
/// </summary>
/// <remarks>
/// <see cref="Right"/> and <see cref="Bottom"/> are exclusive edges. A rectangle with a non-positive
/// width or height is empty and contains nothing.
/// </remarks>
/// <param name="X">The left edge, inclusive, in world units.</param>
/// <param name="Y">The top edge, inclusive, in world units.</param>
/// <param name="Width">The width in world units.</param>
/// <param name="Height">The height in world units.</param>
public readonly record struct WorldRect(int X, int Y, int Width, int Height)
{
    /// <summary>The empty rectangle at the origin.</summary>
    public static readonly WorldRect Zero = new(0, 0, 0, 0);

    /// <summary>Gets the right edge, exclusive.</summary>
    public long Right => (long)X + Width;

    /// <summary>Gets the bottom edge, exclusive.</summary>
    public long Bottom => (long)Y + Height;

    /// <summary>Returns <see langword="true"/> when the rectangle covers no world units.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Returns the world position at the centre of the rectangle.</summary>
    public WorldPosition Center => new(X + (Width / 2), Y + (Height / 2));

    /// <summary>Determines whether a world position lies inside the rectangle.</summary>
    /// <param name="position">The world position to test.</param>
    /// <returns><see langword="true"/> when the position is inside the half-open bounds.</returns>
    public bool Contains(WorldPosition position) =>
        !IsEmpty
        && position.X >= X
        && position.X < Right
        && position.Y >= Y
        && position.Y < Bottom;
}
