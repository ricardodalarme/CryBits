using System;

namespace CryBits.Protocol.Schema.Model;

/// <summary>An inclusive range of retired field ids.</summary>
public readonly struct ReservedRange : IEquatable<ReservedRange>
{
    /// <summary>Initializes a new reserved range.</summary>
    /// <param name="start">First reserved field id, inclusive.</param>
    /// <param name="end">Last reserved field id, inclusive.</param>
    public ReservedRange(int start, int end)
    {
        Start = start;
        End = end;
    }

    /// <summary>First reserved field id, inclusive.</summary>
    public int Start { get; }

    /// <summary>Last reserved field id, inclusive.</summary>
    public int End { get; }

    /// <summary>Returns whether the range contains the given field id.</summary>
    /// <param name="value">Field id to test.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is inside the range.</returns>
    public bool Contains(int value)
    {
        return value >= Start && value <= End;
    }

    /// <summary>Returns whether this range shares at least one id with another range.</summary>
    /// <param name="other">Range to compare with.</param>
    /// <returns><see langword="true"/> when the ranges overlap.</returns>
    public bool Overlaps(ReservedRange other)
    {
        return Start <= other.End && other.Start <= End;
    }

    /// <summary>Returns the range in <c>start-end</c> form using invariant formatting.</summary>
    /// <returns>A canonical range string.</returns>
    public override string ToString()
    {
        return Start.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "-"
            + End.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public bool Equals(ReservedRange other)
    {
        return Start == other.Start && End == other.End;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is ReservedRange other && Equals(other);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            return (Start * 397) ^ End;
        }
    }

    /// <summary>Equality operator.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns><see langword="true"/> when both ranges are identical.</returns>
    public static bool operator ==(ReservedRange left, ReservedRange right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns><see langword="true"/> when the ranges differ.</returns>
    public static bool operator !=(ReservedRange left, ReservedRange right) => !left.Equals(right);
}
