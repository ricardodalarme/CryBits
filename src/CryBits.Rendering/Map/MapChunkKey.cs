using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Rendering.Map;

/// <summary>
/// The cache identity of one rendered map chunk.
/// </summary>
/// <remarks>
/// A chunk draw list depends on the map, the content revision it was built from, and the chunk
/// coordinate. Including the revision means a new publish can never reuse a list built from older
/// pixels, even before the old entries are pruned.
/// </remarks>
/// <param name="Map">The map the chunk belongs to.</param>
/// <param name="Revision">The content revision the chunk was built from.</param>
/// <param name="Coord">The chunk coordinate.</param>
public readonly record struct MapChunkKey(MapId Map, ContentRevision Revision, ChunkCoord Coord);
