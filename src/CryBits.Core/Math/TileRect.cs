using System.Globalization;

namespace CryBits.Core.Math;

/// <summary>
/// An axis-aligned rectangle of tiles.
/// </summary>
/// <remarks>
/// <see cref="Right"/> and <see cref="Bottom"/> are exclusive edges. A rectangle with a
/// non-positive width or height is empty and contains and intersects nothing. Coordinates and
/// extents are <see cref="int"/> values, but an edge whose sum does not fit in an
/// <see cref="int"/> is an overflow error rather than a wrapped value.
/// </remarks>
/// <param name="X">The left edge, inclusive.</param>
/// <param name="Y">The top edge, inclusive.</param>
/// <param name="Width">The width in tiles.</param>
/// <param name="Height">The height in tiles.</param>
public readonly record struct TileRect(int X, int Y, int Width, int Height)
{
    /// <summary>The empty rectangle at the origin.</summary>
    public static readonly TileRect Zero = new(0, 0, 0, 0);

    /// <summary>Gets the right edge, exclusive.</summary>
    /// <exception cref="OverflowException">The sum is outside the <see cref="int"/> range.</exception>
    public int Right => checked(X + Width);

    /// <summary>Gets the bottom edge, exclusive.</summary>
    /// <exception cref="OverflowException">The sum is outside the <see cref="int"/> range.</exception>
    public int Bottom => checked(Y + Height);

    /// <summary>Gets the right edge in 64-bit arithmetic, so it never overflows.</summary>
    private long RightEdge => (long)X + Width;

    /// <summary>Gets the bottom edge in 64-bit arithmetic, so it never overflows.</summary>
    private long BottomEdge => (long)Y + Height;

    /// <summary>Returns <see langword="true"/> when the rectangle covers no tiles.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Determines whether a tile is inside the rectangle.</summary>
    /// <param name="position">The tile to test.</param>
    /// <returns><see langword="true"/> when the tile is inside the half-open bounds.</returns>
    public bool Contains(TilePosition position) =>
        !IsEmpty
        && position.X >= X
        && position.X < RightEdge
        && position.Y >= Y
        && position.Y < BottomEdge;

    /// <summary>Determines whether two rectangles share at least one tile.</summary>
    /// <param name="other">The rectangle to test against.</param>
    /// <returns><see langword="true"/> when the rectangles overlap; touching edges do not count.</returns>
    /// <remarks>
    /// The comparison runs in 64-bit arithmetic, so a rectangle whose exclusive edge overflows an
    /// <see cref="int"/> still intersects itself and its neighbours correctly.
    /// </remarks>
    public bool Intersects(TileRect other) =>
        !IsEmpty
        && !other.IsEmpty
        && X < other.RightEdge
        && other.X < RightEdge
        && Y < other.BottomEdge
        && other.Y < BottomEdge;

    /// <summary>Builds the tile rectangle covered by an inclusive range of chunks.</summary>
    /// <param name="min">The chunk with the lowest coordinates, inclusive.</param>
    /// <param name="max">The chunk with the highest coordinates, inclusive.</param>
    /// <returns>The tile rectangle covering every tile in the chunk range.</returns>
    /// <exception cref="ArgumentException">An axis of <paramref name="max"/> precedes <paramref name="min"/>.</exception>
    /// <exception cref="OverflowException">The rectangle is outside the <see cref="int"/> range.</exception>
    public static TileRect FromChunks(ChunkCoord min, ChunkCoord max)
    {
        if (max.X < min.X)
        {
            throw new ArgumentException("The maximum chunk X must not be less than the minimum chunk X.", nameof(max));
        }

        if (max.Y < min.Y)
        {
            throw new ArgumentException("The maximum chunk Y must not be less than the minimum chunk Y.", nameof(max));
        }

        var width = checked((int)(((long)max.X - min.X + 1) * ChunkCoord.SizeInTiles));
        var height = checked((int)(((long)max.Y - min.Y + 1) * ChunkCoord.SizeInTiles));

        checked
        {
            var x = min.X * ChunkCoord.SizeInTiles;
            var y = min.Y * ChunkCoord.SizeInTiles;

            // Validate the exclusive edges eagerly so the rectangle is never left in a state
            // where Right or Bottom would overflow when a caller reads them.
            _ = x + width;
            _ = y + height;

            return new TileRect(x, y, width, height);
        }
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y},{Width},{Height}");
}
