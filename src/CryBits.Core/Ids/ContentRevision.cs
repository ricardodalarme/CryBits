namespace CryBits.Core.Ids;

/// <summary>
/// Identity of one published revision of the content catalog.
/// </summary>
/// <remarks>
/// Ticks run against a single revision, so the revision is part of the tick context and of the
/// handshake between host and client.
/// </remarks>
public readonly record struct ContentRevision(Guid Value) : IComparable<ContentRevision>
{
    /// <summary>The empty revision. No catalog revision has this value.</summary>
    public static readonly ContentRevision Empty = new(Guid.Empty);

    /// <summary>Returns <see langword="true"/> when this revision carries no value.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <summary>Creates a new, time-ordered UUIDv7 content revision.</summary>
    /// <returns>A non-empty <see cref="ContentRevision"/>.</returns>
    /// <remarks>
    /// Creation is an authority and ingress-boundary operation; the simulation tick must not call
    /// <see cref="New"/>. UUIDv7 ordering is not a deterministic tiebreaker and must not be used as
    /// iteration order in authoritative simulation.
    /// </remarks>
    public static ContentRevision New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public int CompareTo(ContentRevision other) => Value.CompareTo(other.Value);
}
