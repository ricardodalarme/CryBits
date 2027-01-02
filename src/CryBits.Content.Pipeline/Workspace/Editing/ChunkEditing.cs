using System.Collections.Immutable;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>
/// Shrinks the gap between the immutable chunk model and single-tile edits.
/// </summary>
/// <remarks>
/// <para>
/// Every helper returns a new <see cref="MapChunk"/> and never mutates the input. A helper that
/// produces no content change returns the input instance. The caller is responsible for
/// <see cref="Canonicalize"/>, which recomputes the chunk hash from the canonical chunk encoding and
/// drops a chunk that became empty.
/// </para>
/// <para>
/// A layer that becomes entirely default tiles is dropped by <see cref="MapChunk"/>, so a painted-over chunk
/// disappears instead of being published as a dense zero chunk.
/// </para>
/// <para>
/// The chunk hash is the SHA-256 of <see cref="MapChunkCodec"/>'s canonical payload, which is owned by
/// the content compiler and versioned with it. A future codec version bump changes every draft chunk
/// hash by design; the workspace never re-implements the encoding. A golden workspace test pins one
/// fixture hash so that coupling cannot drift silently.
/// </para>
/// </remarks>
internal static class ChunkEditing
{
    /// <summary>Creates the empty payload of a chunk that was never authored.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="revision">The owning map revision, which the compiler stamps on every chunk.</param>
    /// <returns>An empty chunk at the coordinate.</returns>
    internal static MapChunk Empty(ChunkCoord coord, int revision) =>
        new(coord, revision, ContentHash.Empty, null, CollisionMask.Empty);

    /// <summary>Recomputes the canonical content hash of a chunk.</summary>
    /// <param name="chunk">The chunk to canonicalize.</param>
    /// <param name="revision">
    /// The owning map revision. The compiler stamps <see cref="MapDefinition.Revision"/> on every
    /// payload, so the draft must use the same value for its hash to match a recompile.
    /// </param>
    /// <returns>A chunk whose stored hash matches its encoded content.</returns>
    internal static MapChunk Canonicalize(MapChunk chunk, int revision)
    {
        var hash = ContentHash.From(
            MapChunkCodec.Encode(chunk.Coord, revision, chunk.Tiles, chunk.Collision, chunk.Attributes)
        );

        return new MapChunk(chunk.Coord, revision, hash, chunk.Tiles, chunk.Collision, chunk.Attributes);
    }

    /// <summary>Canonicalizes a chunk and reports it as absent when it carries no content.</summary>
    /// <param name="chunk">The chunk to canonicalize.</param>
    /// <param name="revision">The owning map revision.</param>
    /// <returns>The canonical chunk, or <see langword="null"/> when the chunk is empty.</returns>
    internal static object? CanonicalizeOrAbsent(MapChunk chunk, int revision) =>
        chunk.IsEmpty ? null : Canonicalize(chunk, revision);

    /// <summary>Returns a chunk with one tile assigned.</summary>
    /// <param name="chunk">The chunk to edit.</param>
    /// <param name="layer">The layer to edit.</param>
    /// <param name="localIndex">The chunk-local tile index.</param>
    /// <param name="tile">The tile value to store.</param>
    /// <returns>The updated chunk, or the input when the tile already has the requested value.</returns>
    internal static MapChunk WithTile(MapChunk chunk, MapLayerId layer, int localIndex, MapTile tile)
    {
        var current = chunk.Layer(layer);
        var existing = current.IsEmpty ? default : current[localIndex];
        return existing == tile
            ? chunk
            : WithTiles(chunk, chunk.Tiles.SetItem(layer, SetTile(current, localIndex, tile)));
    }

    /// <summary>Returns a chunk without the tiles of one layer.</summary>
    /// <param name="chunk">The chunk to edit.</param>
    /// <param name="layer">The layer to drop.</param>
    /// <returns>The updated chunk, or the input when the layer holds nothing.</returns>
    internal static MapChunk WithoutLayer(MapChunk chunk, MapLayerId layer) =>
        chunk.Tiles.ContainsKey(layer) ? WithTiles(chunk, chunk.Tiles.Remove(layer)) : chunk;

    private static MapChunk WithTiles(MapChunk chunk, ImmutableSortedDictionary<MapLayerId, TileLayer> tiles) =>
        new(chunk.Coord, chunk.Revision, chunk.Hash, tiles, chunk.Collision, chunk.Attributes);

    /// <summary>Returns a chunk with one tile blocked or cleared.</summary>
    /// <param name="chunk">The chunk to edit.</param>
    /// <param name="localIndex">The chunk-local tile index.</param>
    /// <param name="blocked"><see langword="true"/> to block the tile; <see langword="false"/> to clear it.</param>
    /// <returns>The updated chunk, or the input when the collision already has the requested state.</returns>
    internal static MapChunk WithCollision(MapChunk chunk, int localIndex, bool blocked)
    {
        var collision = chunk.Collision.WithBlocked(
            TileGeometry.LocalX(localIndex),
            TileGeometry.LocalY(localIndex),
            blocked
        );

        return ReferenceEquals(collision, chunk.Collision)
            ? chunk
            : new MapChunk(chunk.Coord, chunk.Revision, chunk.Hash, chunk.Tiles, collision, chunk.Attributes);
    }

    /// <summary>Returns a chunk with one sparse attribute assigned or removed.</summary>
    /// <param name="chunk">The chunk to edit.</param>
    /// <param name="localIndex">The chunk-local tile index.</param>
    /// <param name="value">The attribute to store, or <see langword="null"/> / <see cref="TileAttribute.Empty"/> to remove it.</param>
    /// <returns>The updated chunk, or the input when the attribute already has the requested state.</returns>
    internal static MapChunk WithAttribute(MapChunk chunk, int localIndex, TileAttribute? value)
    {
        var attributes = chunk.Attributes;
        if (value is null || value.IsEmpty)
        {
            if (!attributes.ContainsKey(localIndex))
            {
                return chunk;
            }

            attributes = attributes.Remove(localIndex);
        }
        else
        {
            if (attributes.TryGetValue(localIndex, out var existing) && existing == value)
            {
                return chunk;
            }

            attributes = attributes.SetItem(localIndex, value);
        }

        return new MapChunk(chunk.Coord, chunk.Revision, chunk.Hash, chunk.Tiles, chunk.Collision, attributes);
    }

    private static TileLayer SetTile(TileLayer layer, int localIndex, MapTile tile)
    {
        if (layer.IsEmpty)
        {
            layer = new TileLayer(
                ImmutableArray.Create(new ushort[TileLayer.Length]),
                ImmutableArray.Create(new ushort[TileLayer.Length]),
                ImmutableArray.Create(new ushort[TileLayer.Length]),
                ImmutableArray.Create(new TileFlags[TileLayer.Length])
            );
        }

        return new TileLayer(
            layer.AssetIndex.SetItem(localIndex, tile.AssetIndex),
            layer.SourceX.SetItem(localIndex, tile.SourceX),
            layer.SourceY.SetItem(localIndex, tile.SourceY),
            layer.Flags.SetItem(localIndex, tile.Flags)
        );
    }
}
