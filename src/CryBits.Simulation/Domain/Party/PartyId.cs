namespace CryBits.Simulation.Domain.Party;

/// <summary>
/// The stable identity of one party aggregate.
/// </summary>
/// <remarks>
/// <para>
/// A party identity is allocated by <see cref="PartyRegistry"/> from a monotonically increasing counter
/// the coordinator seeds from the world seed, never from a wall clock or a random draw, so two hosts that
/// execute the same command sequence against the same seed observe the same identities.
/// </para>
/// <para>
/// The value is simulation metadata. A client receives the party roster through the reliable social
/// snapshot and never interprets this number itself.
/// </para>
/// </remarks>
/// <param name="Value">The non-zero identity value, or zero for <see cref="Empty"/>.</param>
public readonly record struct PartyId(ulong Value) : IComparable<PartyId>
{
    /// <summary>The "no party" identity. Never assign this value to a real party.</summary>
    public static readonly PartyId Empty = new(0);

    /// <summary>Returns <see langword="true"/> when this identity names no party.</summary>
    public bool IsEmpty => Value == 0;

    /// <inheritdoc />
    public int CompareTo(PartyId other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() => IsEmpty ? "party:none" : $"party:{Value}";
}
