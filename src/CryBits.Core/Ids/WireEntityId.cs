using System.Globalization;

namespace CryBits.Core.Ids;

/// <summary>
/// A compact, session-scoped alias used to refer to an entity on the wire.
/// </summary>
/// <remarks>
/// The value is only meaningful while the owning session is alive; the durable identity is
/// <see cref="EntityKey"/>. Zero is a valid alias, so absence is expressed with
/// <see cref="None"/> rather than a zero sentinel.
/// </remarks>
public readonly record struct WireEntityId(uint Value) : IComparable<WireEntityId>
{
    /// <summary>The explicit "no entity" value. Never use <see langword="default"/> as a sentinel.</summary>
    public static readonly WireEntityId None = new(uint.MaxValue);

    /// <summary>Returns <see langword="true"/> when this alias is <see cref="None"/>.</summary>
    public bool IsNone => Value == uint.MaxValue;

    /// <inheritdoc />
    public int CompareTo(WireEntityId other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    /// <remarks>The numeric value is formatted with the invariant culture.</remarks>
    public override string ToString() =>
        IsNone ? "none" : string.Create(CultureInfo.InvariantCulture, $"{Value}");
}
