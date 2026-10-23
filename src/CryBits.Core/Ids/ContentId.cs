namespace CryBits.Core.Ids;

/// <summary>
/// Phantom-typed content identity.
/// </summary>
/// <remarks>
/// The type argument names the kind of definition the identity belongs to, so identities for
/// different definition kinds cannot be mixed up at compile time. It carries no runtime data.
/// </remarks>
/// <typeparam name="T">Marker type identifying the content definition kind.</typeparam>
public readonly record struct ContentId<T>(Guid Value) : IComparable<ContentId<T>>
{
    /// <summary>The empty content identity. Never assign this to a real definition.</summary>
    public static readonly ContentId<T> Empty = new(Guid.Empty);

    /// <summary>Returns <see langword="true"/> when this identity carries no value.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <summary>Creates a new, time-ordered UUIDv7 content identity.</summary>
    /// <returns>A non-empty <see cref="ContentId{T}"/>.</returns>
    /// <remarks>
    /// Creation is an authority and ingress-boundary operation; the simulation tick must not call
    /// <see cref="New"/>. UUIDv7 ordering is not a deterministic tiebreaker and must not be used as
    /// iteration order in authoritative simulation.
    /// </remarks>
    public static ContentId<T> New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public int CompareTo(ContentId<T> other) => Value.CompareTo(other.Value);
}
