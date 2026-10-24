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
/// <para>
/// The durable model (W6-A/W7-H) identifies a party with a <see cref="Guid"/>. Mapping that durable id to
/// this <see langword="ulong"/> value is an explicit W7-H decision; until it lands, a host must derive the
/// value deterministically from the durable id and the mapping must stay stable across restarts. Never
/// allocate a random value for a restored party.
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
