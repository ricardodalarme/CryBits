using System.Globalization;

namespace CryBits.Core.Math;

/// <summary>
/// A tile coordinate on a map grid.
/// </summary>
/// <remarks>
/// The X axis grows to the right and the Y axis grows downward, so moving up decreases Y.
/// Coordinates may be negative; conversions to chunks and world units use floor division.
/// </remarks>
/// <param name="X">The horizontal tile index.</param>
/// <param name="Y">The vertical tile index.</param>
public readonly record struct TilePosition(int X, int Y)
{
    /// <summary>The tile at the origin.</summary>
    public static readonly TilePosition Zero = new(0, 0);

    /// <summary>Adds a delta without changing the unit.</summary>
    /// <param name="deltaX">The horizontal delta in tiles.</param>
    /// <param name="deltaY">The vertical delta in tiles.</param>
    /// <returns>A new tile position.</returns>
    /// <exception cref="OverflowException">The result is outside the <see cref="int"/> range.</exception>
    public TilePosition Translate(int deltaX, int deltaY) => new(checked(X + deltaX), checked(Y + deltaY));

    /// <summary>Adds two tile deltas.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise sum.</returns>
    /// <exception cref="OverflowException">The result is outside the <see cref="int"/> range.</exception>
    public static TilePosition operator +(TilePosition left, TilePosition right) =>
        new(checked(left.X + right.X), checked(left.Y + right.Y));

    /// <summary>Subtracts one tile delta from another.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise difference.</returns>
    /// <exception cref="OverflowException">The result is outside the <see cref="int"/> range.</exception>
    public static TilePosition operator -(TilePosition left, TilePosition right) =>
        new(checked(left.X - right.X), checked(left.Y - right.Y));

    /// <summary>Converts this tile position to the top-left world unit of the tile.</summary>
    /// <returns>The tile origin in world units.</returns>
    /// <exception cref="OverflowException">The result is outside the <see cref="int"/> range.</exception>
    public WorldPosition ToWorld() => new(checked(X * WorldUnits.PerTile), checked(Y * WorldUnits.PerTile));

    /// <summary>Converts this tile position to the centre of the tile in world units.</summary>
    /// <returns>The tile centre in world units.</returns>
    /// <exception cref="OverflowException">The result is outside the <see cref="int"/> range.</exception>
    public WorldPosition ToWorldCenter() =>
        new(
            checked((X * WorldUnits.PerTile) + (WorldUnits.PerTile / 2)),
            checked((Y * WorldUnits.PerTile) + (WorldUnits.PerTile / 2))
        );

    /// <summary>Converts a world position to the tile that contains it, flooring negative coordinates.</summary>
    /// <param name="position">The world position to convert.</param>
    /// <returns>The containing tile.</returns>
    public static TilePosition FromWorld(WorldPosition position) => position.ToTile();

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y}");
}
