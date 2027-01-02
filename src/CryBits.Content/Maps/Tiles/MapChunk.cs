using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Maps.Tiles;

/// <summary>
/// The immutable payload of one 32×32-tile map chunk.
/// </summary>
/// <remarks>
/// <para>
/// A chunk carries its coordinate, content metadata, the painted tile layers, a collision mask, and the
/// sparse table of authored tile attributes. Only layers with a painted tile are stored, keyed by the id of
/// the map's layer; their draw order and kind belong to <see cref="MapDefinition.Layers"/>. Coordinates are
/// the only spatial key: the chunk does not duplicate X and Y, and its layers store tiles by chunk-local index.
/// </para>
/// <para>
/// Empty chunks are absent from both the map's chunk manifest and its payload lookup instead of being
/// stored as dense zero arrays. The bundle compiler normalizes an empty payload to "absent" and drops
/// its manifest entry; <see cref="IsEmpty"/> is the predicate it uses. Attributes exist only for
/// authored tiles, so an absent entry means "no attribute".
/// </para>
/// <para>
/// <see cref="AttributeKeys"/> and <see cref="SortedAttributes"/> expose the sparse table in ascending
/// local-index order. A bundle serializes chunk payloads in the manifest order of
/// <see cref="MapDefinition.Chunks"/> and the attributes of each chunk in that ascending local-index
/// order, so two chunks authored in different insertion orders produce identical bytes.
/// </para>
/// </remarks>
public sealed class MapChunk
{
    private static readonly ImmutableArray<int> EmptyKeys = [];
    private static readonly ImmutableArray<KeyValuePair<int, TileAttribute>> EmptyAttributes = [];
    private readonly ImmutableArray<int> _attributeKeys;
    private readonly ImmutableArray<KeyValuePair<int, TileAttribute>> _sortedAttributes;

    /// <summary>Creates a map chunk.</summary>
    /// <param name="coord">The coordinate of the chunk.</param>
    /// <param name="revision">The content revision of the chunk.</param>
    /// <param name="hash">The content hash of the chunk.</param>
    /// <param name="tiles">The tile layers by layer id, or <see langword="null"/> for none. Blank layers are dropped.</param>
    /// <param name="collision">The collision mask.</param>
    /// <param name="attributes">
    /// The sparse tile attributes keyed by local tile index, or <see langword="null"/> for none. Every
    /// key must be in the range 0 through 1023.
    /// </param>
    /// <exception cref="ArgumentNullException">The collision mask is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="attributes"/> contains a key outside the chunk or a <see langword="null"/>
    /// value.
    /// </exception>
    public MapChunk(
        ChunkCoord coord,
        int revision,
        ContentHash hash,
        ImmutableSortedDictionary<MapLayerId, TileLayer>? tiles,
        CollisionMask collision,
        ImmutableDictionary<int, TileAttribute>? attributes = null
    )
    {
        ArgumentNullException.ThrowIfNull(collision);

        Coord = coord;
        Revision = revision;
        Hash = hash;
        Tiles = Painted(tiles);
        Collision = collision;
        Attributes = BuildAttributes(attributes, out _attributeKeys, out _sortedAttributes);
    }

    /// <summary>The coordinate of the chunk on the chunk grid.</summary>
    public ChunkCoord Coord { get; }

    /// <summary>The content revision of the chunk.</summary>
    public int Revision { get; }

    /// <summary>The content hash of the chunk.</summary>
    public ContentHash Hash { get; }

    /// <summary>The painted tile layers by layer id, in ascending id order.</summary>
    public ImmutableSortedDictionary<MapLayerId, TileLayer> Tiles { get; }

    /// <summary>The tiles of one layer, <see cref="TileLayer.Empty"/> when nothing is painted on it.</summary>
    /// <param name="layer">The layer identity.</param>
    public TileLayer Layer(MapLayerId layer) => Tiles.TryGetValue(layer, out var tiles) ? tiles : TileLayer.Empty;

    /// <summary>The collision mask of the chunk.</summary>
    public CollisionMask Collision { get; }

    /// <summary>The sparse tile attributes keyed by chunk-local tile index.</summary>
    public ImmutableDictionary<int, TileAttribute> Attributes { get; }

    /// <summary>The authored attribute keys in ascending local-index order.</summary>
    public ImmutableArray<int> AttributeKeys => _attributeKeys;

    /// <summary>
    /// The authored attributes sorted by ascending local index, which is the canonical order used by
    /// the bundle compiler.
    /// </summary>
    public ImmutableArray<KeyValuePair<int, TileAttribute>> SortedAttributes => _sortedAttributes;

    /// <summary>
    /// Returns <see langword="true"/> when the chunk carries no authored data: no painted
    /// layer, a fully walkable collision mask, and no attributes.
    /// </summary>
    /// <remarks>
    /// An empty chunk is not published. The bundle compiler omits the payload and its manifest entry
    /// rather than storing a dense zero chunk.
    /// </remarks>
    public bool IsEmpty => Tiles.IsEmpty && Collision.Count == 0 && Attributes.Count == 0;

    /// <summary>Gets the attribute authored on a chunk-local tile.</summary>
    /// <param name="localIndex">The local tile index in the range 0 through 1023.</param>
    /// <returns>The authored attribute.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="localIndex"/> is outside the chunk.</exception>
    /// <exception cref="KeyNotFoundException">The tile has no authored attribute.</exception>
    public TileAttribute GetAttribute(int localIndex)
    {
        TileGeometry.ValidateLocalIndex(localIndex);
        return Attributes.TryGetValue(localIndex, out var attribute)
            ? attribute
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"No tile attribute is authored at local index {localIndex}.")
            );
    }

    /// <summary>Attempts to get the attribute authored on a chunk-local tile.</summary>
    /// <param name="localIndex">The local tile index in the range 0 through 1023.</param>
    /// <param name="attribute">The authored attribute, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when the tile has an authored attribute.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="localIndex"/> is outside the chunk.</exception>
    public bool TryGetAttribute(int localIndex, [MaybeNullWhen(false)] out TileAttribute attribute)
    {
        TileGeometry.ValidateLocalIndex(localIndex);
        return Attributes.TryGetValue(localIndex, out attribute);
    }

    private static ImmutableSortedDictionary<MapLayerId, TileLayer> Painted(
        ImmutableSortedDictionary<MapLayerId, TileLayer>? tiles
    )
    {
        if (tiles is null)
        {
            return ImmutableSortedDictionary<MapLayerId, TileLayer>.Empty;
        }

        foreach (var (id, layer) in tiles)
        {
            if (layer.IsBlank)
            {
                tiles = tiles.Remove(id);
            }
        }

        return tiles;
    }

    /// <summary>Copies, validates, and canonically orders the sparse attribute table.</summary>
    /// <param name="attributes">The authored attributes, or <see langword="null"/> for none.</param>
    /// <param name="keys">The validated keys in ascending order.</param>
    /// <param name="sorted">The validated pairs in ascending key order.</param>
    /// <returns>A validated immutable dictionary.</returns>
    private static ImmutableDictionary<int, TileAttribute> BuildAttributes(
        ImmutableDictionary<int, TileAttribute>? attributes,
        out ImmutableArray<int> keys,
        out ImmutableArray<KeyValuePair<int, TileAttribute>> sorted
    )
    {
        if (attributes is null || attributes.Count == 0)
        {
            keys = EmptyKeys;
            sorted = EmptyAttributes;
            return [];
        }

        var builder = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        foreach (var pair in attributes)
        {
            if ((uint)pair.Key >= TileGeometry.TilesPerChunk)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"A tile attribute key must be between 0 and {TileGeometry.TilesPerChunk - 1}, but it is {pair.Key}."
                    ),
                    nameof(attributes)
                );
            }

            if (pair.Value is null)
            {
                throw new ArgumentException("A tile attribute table cannot contain null values.", nameof(attributes));
            }

            builder.Add(pair.Key, pair.Value);
        }

        var dictionary = builder.ToImmutable();
        var pairs = new KeyValuePair<int, TileAttribute>[dictionary.Count];
        var index = 0;
        foreach (var pair in dictionary)
        {
            pairs[index++] = pair;
        }

        Array.Sort(pairs, static (left, right) => left.Key.CompareTo(right.Key));

        var sortedKeys = new int[pairs.Length];
        for (var i = 0; i < pairs.Length; i++)
        {
            sortedKeys[i] = pairs[i].Key;
        }

        keys = ImmutableArray.Create(sortedKeys);
        sorted = ImmutableArray.Create(pairs);
        return dictionary;
    }
}
