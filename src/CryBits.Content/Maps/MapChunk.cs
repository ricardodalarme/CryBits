using CryBits.Core.Hashing;
using CryBits.Core.Math;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Content.Maps;

/// <summary>
/// The immutable payload of one 32×32-tile map chunk.
/// </summary>
/// <remarks>
/// <para>
/// A chunk carries its coordinate, content metadata, the ground and fringe layers, a collision mask,
/// and the sparse table of authored tile attributes. Coordinates are the only spatial key: the chunk
/// does not duplicate X and Y, and its layers store tiles by chunk-local index.
/// </para>
/// <para>
/// Empty chunks are absent from <see cref="MapContent"/> instead of being stored as dense zero
/// arrays. Attributes exist only for authored tiles, so an absent entry means "no attribute".
/// </para>
/// </remarks>
public sealed class MapChunk
{
    private readonly ImmutableDictionary<int, TileAttribute> _attributes;

    /// <summary>Creates a map chunk.</summary>
    /// <param name="coord">The coordinate of the chunk.</param>
    /// <param name="revision">The content revision of the chunk.</param>
    /// <param name="hash">The content hash of the chunk.</param>
    /// <param name="ground">The ground layer.</param>
    /// <param name="fringe">The fringe layer.</param>
    /// <param name="collision">The collision mask.</param>
    /// <param name="attributes">
    /// The sparse tile attributes keyed by local tile index, or <see langword="null"/> for none. Every
    /// key must be in the range 0 through 1023.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// A layer or the collision mask is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="attributes"/> contains a key outside the chunk or a <see langword="null"/>
    /// value.
    /// </exception>
    public MapChunk(
        ChunkCoord coord,
        int revision,
        ContentHash hash,
        TileLayer ground,
        TileLayer fringe,
        CollisionMask collision,
        ImmutableDictionary<int, TileAttribute>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(fringe);
        ArgumentNullException.ThrowIfNull(collision);

        Coord = coord;
        Revision = revision;
        Hash = hash;
        Ground = ground;
        Fringe = fringe;
        Collision = collision;
        _attributes = BuildAttributes(attributes);
    }

    /// <summary>The coordinate of the chunk on the chunk grid.</summary>
    public ChunkCoord Coord { get; }

    /// <summary>The content revision of the chunk.</summary>
    public int Revision { get; }

    /// <summary>The content hash of the chunk.</summary>
    public ContentHash Hash { get; }

    /// <summary>The ground tile layer.</summary>
    public TileLayer Ground { get; }

    /// <summary>The fringe tile layer drawn above the ground layer.</summary>
    public TileLayer Fringe { get; }

    /// <summary>The collision mask of the chunk.</summary>
    public CollisionMask Collision { get; }

    /// <summary>The sparse tile attributes keyed by chunk-local tile index.</summary>
    public ImmutableDictionary<int, TileAttribute> Attributes => _attributes;

    /// <summary>Gets the attribute authored on a chunk-local tile.</summary>
    /// <param name="localIndex">The local tile index in the range 0 through 1023.</param>
    /// <returns>The authored attribute.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="localIndex"/> is outside the chunk.</exception>
    /// <exception cref="KeyNotFoundException">The tile has no authored attribute.</exception>
    public TileAttribute GetAttribute(int localIndex)
    {
        TileGeometry.ValidateLocalIndex(localIndex);
        return _attributes.TryGetValue(localIndex, out var attribute)
            ? attribute
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"No tile attribute is authored at local index {localIndex}."));
    }

    /// <summary>Attempts to get the attribute authored on a chunk-local tile.</summary>
    /// <param name="localIndex">The local tile index in the range 0 through 1023.</param>
    /// <param name="attribute">The authored attribute, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when the tile has an authored attribute.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="localIndex"/> is outside the chunk.</exception>
    public bool TryGetAttribute(int localIndex, [MaybeNullWhen(false)] out TileAttribute attribute)
    {
        TileGeometry.ValidateLocalIndex(localIndex);
        return _attributes.TryGetValue(localIndex, out attribute);
    }

    /// <summary>Copies and validates the sparse attribute table.</summary>
    /// <param name="attributes">The authored attributes, or <see langword="null"/> for none.</param>
    /// <returns>A validated immutable dictionary.</returns>
    private static ImmutableDictionary<int, TileAttribute> BuildAttributes(
        ImmutableDictionary<int, TileAttribute>? attributes)
    {
        if (attributes is null || attributes.Count == 0)
        {
            return ImmutableDictionary<int, TileAttribute>.Empty;
        }

        var builder = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        foreach (var pair in attributes)
        {
            if ((uint)pair.Key >= TileGeometry.TilesPerChunk)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"A tile attribute key must be between 0 and {TileGeometry.TilesPerChunk - 1}, but it is {pair.Key}."),
                    nameof(attributes));
            }

            if (pair.Value is null)
            {
                throw new ArgumentException(
                    "A tile attribute table cannot contain null values.",
                    nameof(attributes));
            }

            builder.Add(pair.Key, pair.Value);
        }

        return builder.ToImmutable();
    }
}
