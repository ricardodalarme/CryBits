namespace CryBits.Core.Ids;

/// <summary>
/// Stable identity of a map definition.
/// </summary>
public readonly record struct MapId(Guid Value) : IComparable<MapId>
{
    /// <summary>The empty map identity. Never assign this to a real map.</summary>
    public static readonly MapId Empty = new(Guid.Empty);

    /// <summary>Returns <see langword="true"/> when this identity carries no value.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <summary>Creates a new, time-ordered UUIDv7 map identity.</summary>
    /// <returns>A non-empty <see cref="MapId"/>.</returns>
    /// <remarks>
    /// Creation is an authority and ingress-boundary operation; the simulation tick must not call
    /// <see cref="New"/>. UUIDv7 ordering is not a deterministic tiebreaker and must not be used as
    /// iteration order in authoritative simulation.
    /// </remarks>
    public static MapId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public int CompareTo(MapId other) => Value.CompareTo(other.Value);
}
