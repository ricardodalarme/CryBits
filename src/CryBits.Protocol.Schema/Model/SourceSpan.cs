namespace CryBits.Protocol.Schema.Model;

/// <summary>
/// A half-open character range in schema source text together with the one-based
/// line and column of its first character.
/// </summary>
public readonly struct SourceSpan : IEquatable<SourceSpan>
{
    /// <summary>Initializes a new span.</summary>
    /// <param name="start">Zero-based character offset of the first character.</param>
    /// <param name="length">Number of characters covered by the span.</param>
    /// <param name="line">One-based line number of the first character.</param>
    /// <param name="column">One-based column number of the first character.</param>
    public SourceSpan(int start, int length, int line, int column)
    {
        Start = start;
        Length = length;
        Line = line;
        Column = column;
    }

    /// <summary>Zero-based character offset of the first character.</summary>
    public int Start { get; }

    /// <summary>Number of characters covered by the span.</summary>
    public int Length { get; }

    /// <summary>One-based line number of the first character.</summary>
    public int Line { get; }

    /// <summary>One-based column number of the first character.</summary>
    public int Column { get; }

    /// <summary>Zero-based character offset one past the last character.</summary>
    public int End => Start + Length;

    /// <summary>
    /// A span without position information. Used for synthesized values that do not
    /// originate from any token.
    /// </summary>
    public static SourceSpan None => default;

    /// <summary>Returns the span in <c>line:column</c> form using invariant formatting.</summary>
    /// <returns>A diagnostic-friendly position string.</returns>
    public override string ToString()
    {
        return Line.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ":"
            + Column.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public bool Equals(SourceSpan other)
    {
        return Start == other.Start
            && Length == other.Length
            && Line == other.Line
            && Column == other.Column;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is SourceSpan other && Equals(other);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            int hash = Start;
            hash = (hash * 397) ^ Length;
            hash = (hash * 397) ^ Line;
            hash = (hash * 397) ^ Column;
            return hash;
        }
    }

    /// <summary>Equality operator.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns><see langword="true"/> when both spans are identical.</returns>
    public static bool operator ==(SourceSpan left, SourceSpan right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns><see langword="true"/> when the spans differ.</returns>
    public static bool operator !=(SourceSpan left, SourceSpan right) => !left.Equals(right);
}
