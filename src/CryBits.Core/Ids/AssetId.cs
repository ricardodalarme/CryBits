namespace CryBits.Core.Ids;

/// <summary>
/// Stable identity of a binary asset such as a texture, sound, or imported file.
/// </summary>
public readonly record struct AssetId(Guid Value) : IComparable<AssetId>
{
    /// <summary>The empty asset identity. Never assign this to a real asset.</summary>
    public static readonly AssetId Empty = new(Guid.Empty);

    /// <summary>Returns <see langword="true"/> when this identity carries no value.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <summary>Creates a new, time-ordered UUIDv7 asset identity.</summary>
    /// <returns>A non-empty <see cref="AssetId"/>.</returns>
    /// <remarks>
    /// Creation is an authority and ingress-boundary operation; the simulation tick must not call
    /// <see cref="New"/>. UUIDv7 ordering is not a deterministic tiebreaker and must not be used as
    /// iteration order in authoritative simulation.
    /// </remarks>
    public static AssetId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public int CompareTo(AssetId other) => Value.CompareTo(other.Value);
}
