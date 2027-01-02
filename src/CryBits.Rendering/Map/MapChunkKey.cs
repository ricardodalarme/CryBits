using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Rendering.Map;

/// <summary>
/// The cache identity of one rendered map chunk.
/// </summary>
/// <remarks>
/// <para>
/// A chunk draw list depends on the map, the content revision it was built from, the chunk
/// coordinate, and the chunk payload hash. Including the revision means a new publish can never reuse
/// a list built from older pixels, even before the old entries are pruned.
/// </para>
/// <para>
/// The hash is the identity of the pixels themselves, so an editor that edits a chunk without bumping
/// the published revision still misses the cache instead of redrawing the previous tile list.
/// </para>
/// <para>
/// A chunk draw list also depends on the map's layers, which the payload hash does not cover: reordering them or
/// changing a kind leaves every chunk byte alone. The layer list is compared by instance, so any new list of a
/// changed definition misses the cache.
/// </para>
/// </remarks>
/// <param name="Map">The map the chunk belongs to.</param>
/// <param name="Revision">The content revision the chunk was built from.</param>
/// <param name="Coord">The chunk coordinate.</param>
/// <param name="Hash">The content hash of the chunk payload.</param>
/// <param name="Layers">The layer list of the map definition.</param>
public readonly record struct MapChunkKey(
    MapId Map,
    ContentRevision Revision,
    ChunkCoord Coord,
    ContentHash Hash,
    ImmutableArray<MapLayer> Layers
);
