using CryBits.Core.Math;

namespace CryBits.Rendering.DrawLists;

/// <summary>
/// An integer position in screen pixels.
/// </summary>
/// <param name="X">The horizontal pixel offset from the left edge.</param>
/// <param name="Y">The vertical pixel offset from the top edge.</param>
public readonly record struct ScreenPoint(int X, int Y)
{
    /// <summary>The top-left screen pixel.</summary>
    public static readonly ScreenPoint Origin = new(0, 0);
}

/// <summary>
/// An axis-aligned rectangle in world units.
/// </summary>
/// <remarks>
/// <see cref="Right"/> and <see cref="Bottom"/> are exclusive edges, exactly like
/// <see cref="TileRect"/>. A rectangle with a non-positive width or height is empty and constrains
/// nothing.
/// </remarks>
/// <param name="X">The left edge, inclusive.</param>
/// <param name="Y">The top edge, inclusive.</param>
/// <param name="Width">The width in world units.</param>
/// <param name="Height">The height in world units.</param>
public readonly record struct WorldBounds(int X, int Y, int Width, int Height)
{
    /// <summary>The right edge, exclusive.</summary>
    /// <exception cref="OverflowException">The sum is outside the <see cref="int"/> range.</exception>
    public int Right => checked(X + Width);

    /// <summary>The bottom edge, exclusive.</summary>
    /// <exception cref="OverflowException">The sum is outside the <see cref="int"/> range.</exception>
    public int Bottom => checked(Y + Height);

    /// <summary>Returns whether the rectangle encloses no world unit.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Converts a tile rectangle to the world units it covers.</summary>
    /// <param name="tiles">The tile rectangle.</param>
    /// <returns>The world rectangle covering <paramref name="tiles"/>.</returns>
    /// <exception cref="OverflowException">A converted edge is outside the <see cref="int"/> range.</exception>
    public static WorldBounds FromTiles(TileRect tiles)
    {
        return new WorldBounds(
            checked(tiles.X * WorldUnits.PerTile),
            checked(tiles.Y * WorldUnits.PerTile),
            checked(tiles.Width * WorldUnits.PerTile),
            checked(tiles.Height * WorldUnits.PerTile)
        );
    }
}
