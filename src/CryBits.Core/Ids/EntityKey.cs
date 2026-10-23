namespace CryBits.Core.Ids;

/// <summary>
/// Stable, world-independent identity of an entity.
/// </summary>
/// <remarks>
/// An <see cref="EntityKey"/> survives serialization and reconnects. It is not the same thing as
/// <see cref="EntityHandle"/>, which is a process-local slot handle, or <see cref="WireEntityId"/>,
/// which is only meaningful for the lifetime of a session.
/// </remarks>
public readonly record struct EntityKey(Guid Value) : IComparable<EntityKey>
{
    /// <summary>The empty entity key. Never assign this to a real entity.</summary>
    public static readonly EntityKey Empty = new(Guid.Empty);

    /// <summary>Returns <see langword="true"/> when this key carries no value.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <summary>Creates a new, time-ordered UUIDv7 entity key.</summary>
    /// <returns>A non-empty <see cref="EntityKey"/>.</returns>
    /// <remarks>
    /// Creation is an authority and ingress-boundary operation; the simulation tick must not call
    /// <see cref="New"/>. UUIDv7 ordering is not a deterministic tiebreaker and must not be used as
    /// iteration order in authoritative simulation.
    /// </remarks>
    public static EntityKey New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public int CompareTo(EntityKey other) => Value.CompareTo(other.Value);
}
