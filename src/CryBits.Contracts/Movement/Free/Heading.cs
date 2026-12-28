using CryBits.Core.Math;

namespace CryBits.Contracts.Movement.Free;

/// <summary>
/// A movement direction stored as one byte: none, or one of <see cref="Count"/> angles.
/// </summary>
/// <remarks>
/// Index 1 points right and indexes grow clockwise on screen, because Y grows downward. Vectors come
/// from an integer table, so every computer moves the same way and diagonals are not faster.
/// </remarks>
/// <param name="Value">Zero for no direction, otherwise 1 to <see cref="Count"/>.</param>
public readonly record struct Heading(byte Value)
{
    /// <summary>The number of distinct angles.</summary>
    public const int Count = 64;

    /// <summary>The length of every vector returned by <see cref="Vector"/>.</summary>
    public const int Scale = 16384;

    private const int Quarter = Count / 4;

    // Scale * cos(i * 90 / 16 degrees), rounded.
    private static readonly short[] Cosines =
    [
        16384,
        16305,
        16069,
        15679,
        15137,
        14449,
        13623,
        12665,
        11585,
        10394,
        9102,
        7723,
        6270,
        4756,
        3196,
        1606,
        0,
    ];

    /// <summary>No movement.</summary>
    public static Heading None => default;

    /// <summary>Positive X.</summary>
    public static Heading Right => new(1);

    /// <summary>Positive Y.</summary>
    public static Heading Down => new(1 + Quarter);

    /// <summary>Negative X.</summary>
    public static Heading Left => new(1 + (2 * Quarter));

    /// <summary>Negative Y.</summary>
    public static Heading Up => new(1 + (3 * Quarter));

    /// <summary>
    /// Gets the direction as a vector of length <see cref="Scale"/>, or zero for <see cref="None"/> and
    /// for values above <see cref="Count"/>, so untrusted input cannot move anyone.
    /// </summary>
    public (int X, int Y) Vector
    {
        get
        {
            if (Value is 0 or > Count)
            {
                return (0, 0);
            }

            var (quadrant, step) = Math.DivRem(Value - 1, Quarter);
            int a = Cosines[step];
            int b = Cosines[Quarter - step];
            return quadrant switch
            {
                0 => (a, b),
                1 => (-b, a),
                2 => (-a, -b),
                _ => (b, -a),
            };
        }
    }

    /// <summary>
    /// Gets the four-way facing to animate: the dominant axis, horizontal on an exact diagonal.
    /// </summary>
    public Direction Facing
    {
        get
        {
            var (x, y) = Vector;
            if (x == 0 && y == 0)
            {
                return Direction.None;
            }

            if (Math.Abs(x) >= Math.Abs(y))
            {
                return x > 0 ? Direction.Right : Direction.Left;
            }

            return y > 0 ? Direction.Down : Direction.Up;
        }
    }

    /// <summary>
    /// Gets the heading closest to a vector, for turning keys, a stick or a path segment into input.
    /// </summary>
    /// <param name="x">The horizontal component, positive to the right.</param>
    /// <param name="y">The vertical component, positive downward.</param>
    /// <returns>The closest heading, or <see cref="None"/> for the zero vector.</returns>
    public static Heading FromVector(int x, int y)
    {
        var best = None;
        var bestDot = 0L;
        for (var value = 1; x != 0 || y != 0; value++)
        {
            var heading = new Heading((byte)value);
            var (vx, vy) = heading.Vector;
            var dot = ((long)x * vx) + ((long)y * vy);
            if (dot > bestDot)
            {
                (best, bestDot) = (heading, dot);
            }

            if (value == Count)
            {
                break;
            }
        }

        return best;
    }
}
