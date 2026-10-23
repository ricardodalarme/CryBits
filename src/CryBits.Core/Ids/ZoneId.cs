namespace CryBits.Core.Ids;

/// <summary>
/// Stable identity of a map zone.
/// </summary>
public readonly record struct ZoneId(Guid Value) : IComparable<ZoneId>
{
    /// <summary>The empty zone identity. Never assign this to a real zone.</summary>
    public static readonly ZoneId Empty = new(Guid.Empty);

    /// <summary>Returns <see langword="true"/> when this identity carries no value.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <summary>Creates a new, time-ordered UUIDv7 zone identity.</summary>
    /// <returns>A non-empty <see cref="ZoneId"/>.</returns>
    /// <remarks>
    /// Creation is an authority and ingress-boundary operation; the simulation tick must not call
    /// <see cref="New"/>. UUIDv7 ordering is not a deterministic tiebreaker and must not be used as
    /// iteration order in authoritative simulation.
    /// </remarks>
    public static ZoneId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public int CompareTo(ZoneId other) => Value.CompareTo(other.Value);
}
