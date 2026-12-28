namespace CryBits.Core.Math;

/// <summary>
/// Integer-only arithmetic helpers used by the simulation.
/// </summary>
/// <remarks>
/// The helpers exist so that every subsystem rounds, divides, and interpolates in exactly the same
/// way. C# integer division truncates toward zero, which is wrong for negative world coordinates;
/// use <see cref="FloorDiv"/> and <see cref="CeilDiv"/> instead of the <c>/</c> operator whenever the
/// sign of the operand is not known to be non-negative.
/// </remarks>
public static class IntegerMath
{
    /// <summary>Divides and rounds toward negative infinity.</summary>
    /// <param name="value">The dividend. May be negative.</param>
    /// <param name="divisor">The divisor. Must be positive.</param>
    /// <returns>The largest integer less than or equal to <paramref name="value"/> / <paramref name="divisor"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="divisor"/> is not positive.</exception>
    public static int FloorDiv(int value, int divisor)
    {
        if (divisor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(divisor), divisor, "The divisor must be positive.");
        }

        var quotient = value / divisor;
        if (value % divisor < 0)
        {
            quotient--;
        }

        return quotient;
    }

    /// <summary>Divides and rounds toward positive infinity.</summary>
    /// <param name="value">The dividend. May be negative.</param>
    /// <param name="divisor">The divisor. Must be positive.</param>
    /// <returns>The smallest integer greater than or equal to <paramref name="value"/> / <paramref name="divisor"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="divisor"/> is not positive.</exception>
    public static int CeilDiv(int value, int divisor)
    {
        if (divisor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(divisor), divisor, "The divisor must be positive.");
        }

        var quotient = value / divisor;
        if (value % divisor > 0)
        {
            quotient++;
        }

        return quotient;
    }

    /// <summary>Constrains a value to an inclusive range.</summary>
    /// <param name="value">The value to constrain.</param>
    /// <param name="min">The inclusive lower bound.</param>
    /// <param name="max">The inclusive upper bound.</param>
    /// <returns><paramref name="value"/> when it is inside the range, otherwise the nearest bound.</returns>
    /// <exception cref="ArgumentException"><paramref name="min"/> is greater than <paramref name="max"/>.</exception>
    public static int Clamp(int value, int min, int max)
    {
        if (min > max)
        {
            throw new ArgumentException("The minimum must not be greater than the maximum.", nameof(min));
        }

        if (value < min)
        {
            return min;
        }

        return value > max ? max : value;
    }

    /// <summary>Returns the smaller of two values.</summary>
    /// <param name="a">The first value.</param>
    /// <param name="b">The second value.</param>
    /// <returns><paramref name="a"/> when it is smaller, otherwise <paramref name="b"/>.</returns>
    public static int Min(int a, int b) => a < b ? a : b;

    /// <summary>Returns the larger of two values.</summary>
    /// <param name="a">The first value.</param>
    /// <param name="b">The second value.</param>
    /// <returns><paramref name="a"/> when it is larger, otherwise <paramref name="b"/>.</returns>
    public static int Max(int a, int b) => a > b ? a : b;

    /// <summary>Computes the integer square root using Newton's method.</summary>
    /// <param name="value">The value to take the square root of. Must not be negative.</param>
    /// <returns>The largest integer whose square is less than or equal to <paramref name="value"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is negative.</exception>
    public static long Sqrt(long value)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Cannot compute the integer square root of a negative value."
            );
        }

        if (value == 0)
        {
            return 0;
        }

        var estimate = value;
        var next = (estimate / 2) + (estimate % 2);
        while (next < estimate)
        {
            estimate = next;
            next = (estimate + (value / estimate)) / 2;
        }

        return estimate;
    }

    /// <summary>Multiplies and divides in 64-bit arithmetic so the intermediate product cannot overflow.</summary>
    /// <param name="value">The value to multiply.</param>
    /// <param name="multiplier">The multiplier.</param>
    /// <param name="divisor">The divisor. Must not be zero.</param>
    /// <returns>The truncated quotient, rounded toward zero like the <c>/</c> operator.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="divisor"/> is zero.</exception>
    /// <exception cref="OverflowException">The result is outside the <see cref="int"/> range.</exception>
    public static int MulDiv(int value, int multiplier, int divisor)
    {
        if (divisor == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(divisor), divisor, "The divisor must not be zero.");
        }

        var product = (long)value * multiplier;
        return checked((int)(product / divisor));
    }

    /// <summary>Determines whether a value is a positive power of two.</summary>
    /// <param name="value">The value to test.</param>
    /// <returns><see langword="true"/> for 1, 2, 4, 8, and so on; <see langword="false"/> for zero, negatives, and other values.</returns>
    public static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;
}
