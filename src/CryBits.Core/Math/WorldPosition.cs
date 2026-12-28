namespace CryBits.Core.Math;

/// <summary>
/// An integer position in sub-tile world units.
/// </summary>
/// <remarks>
/// One tile edge is <see cref="WorldUnits.PerTile"/> world units. The X axis grows to the right and
/// the Y axis grows downward. No floating point is involved anywhere in this type.
/// </remarks>
/// <param name="X">The horizontal offset in world units.</param>
/// <param name="Y">The vertical offset in world units.</param>
public readonly record struct WorldPosition(int X, int Y)
{
    /// <summary>The world position at the origin.</summary>
    public static readonly WorldPosition Zero = new(0, 0);

    /// <summary>Converts a tile position to the top-left world unit of that tile.</summary>
    /// <param name="tile">The tile position to convert.</param>
    /// <returns>The tile origin in world units.</returns>
    public static WorldPosition FromTile(TilePosition tile) => tile.ToWorld();

    /// <summary>Converts this world position to the tile that contains it.</summary>
    /// <returns>The containing tile, using floor division for negative coordinates.</returns>
    public TilePosition ToTile() =>
        new(IntegerMath.FloorDiv(X, WorldUnits.PerTile), IntegerMath.FloorDiv(Y, WorldUnits.PerTile));

    /// <summary>Adds a delta without changing the unit.</summary>
    /// <param name="deltaX">The horizontal delta in world units.</param>
    /// <param name="deltaY">The vertical delta in world units.</param>
    /// <returns>A new world position.</returns>
    /// <exception cref="OverflowException">The result is outside the <see cref="int"/> range.</exception>
    public WorldPosition Translate(int deltaX, int deltaY) => new(checked(X + deltaX), checked(Y + deltaY));

    /// <summary>Computes the squared distance to another position in world units.</summary>
    /// <param name="other">The other position.</param>
    /// <returns>The squared distance, avoiding the rounding of a square root.</returns>
    /// <exception cref="OverflowException">The squared distance does not fit in a <see cref="long"/>.</exception>
    public long DistanceSquared(WorldPosition other)
    {
        var deltaX = (long)X - other.X;
        var deltaY = (long)Y - other.Y;
        return checked((deltaX * deltaX) + (deltaY * deltaY));
    }

    /// <summary>Interpolates between two positions with integer arithmetic.</summary>
    /// <param name="from">The position at factor 0.</param>
    /// <param name="to">The position at factor 1.</param>
    /// <param name="numerator">The numerator of the interpolation factor.</param>
    /// <param name="denominator">The denominator of the interpolation factor. Must be positive.</param>
    /// <returns>
    /// The interpolated position. A factor outside 0..1 extrapolates.
    /// </returns>
    /// <remarks>
    /// The scaled delta from <paramref name="from"/> to <paramref name="to"/> is rounded half away
    /// from zero, so an exact tie resolves toward <paramref name="to"/>. That is not the same as
    /// rounding the final coordinate away from zero.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="denominator"/> is not positive.</exception>
    /// <exception cref="OverflowException">A result component is outside the <see cref="int"/> range.</exception>
    public static WorldPosition Lerp(WorldPosition from, WorldPosition to, int numerator, int denominator)
    {
        if (denominator <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(denominator),
                denominator,
                "The denominator must be positive."
            );
        }

        return new WorldPosition(
            checked((int)LerpComponent(from.X, to.X, numerator, denominator)),
            checked((int)LerpComponent(from.Y, to.Y, numerator, denominator))
        );
    }

    private static long LerpComponent(int from, int to, int numerator, int denominator)
    {
        var delta = (long)to - from;
        var scaled = checked(delta * numerator);
        var quotient = scaled / denominator;
        var remainder = scaled % denominator;

        var doubledRemainder = remainder * 2;
        if (doubledRemainder >= denominator)
        {
            quotient++;
        }
        else if (doubledRemainder <= -denominator)
        {
            quotient--;
        }

        return from + quotient;
    }
}
