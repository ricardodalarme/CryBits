namespace CryBits.Simulation.Domain.Trade;

/// <summary>
/// The stable identity of one trade session.
/// </summary>
/// <remarks>
/// A trade session is ephemeral: the identity is allocated by <see cref="TradeRegistry"/> from a
/// monotonically increasing counter the coordinator seeds deterministically, so a replay allocates the same
/// identities. It is audit data, not authoritatively durable state.
/// </remarks>
/// <param name="Value">The non-zero identity value, or zero for <see cref="Empty"/>.</param>
public readonly record struct TradeId(ulong Value) : IComparable<TradeId>
{
    /// <summary>The "no trade" identity.</summary>
    public static readonly TradeId Empty = new(0);

    /// <summary>Returns <see langword="true"/> when this identity names no trade.</summary>
    public bool IsEmpty => Value == 0;

    /// <inheritdoc />
    public int CompareTo(TradeId other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() => IsEmpty ? "trade:none" : $"trade:{Value}";
}
