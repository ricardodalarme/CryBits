using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Maps.Tiles;

/// <summary>
/// One entry of a map's chunk manifest: the chunk coordinate and the hash of its content.
/// </summary>
/// <param name="Coord">The chunk coordinate.</param>
/// <param name="Hash">The content hash of the chunk.</param>
public readonly record struct ChunkEntry(ChunkCoord Coord, ContentHash Hash);
