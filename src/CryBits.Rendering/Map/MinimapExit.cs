using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Rendering.Map;

/// <summary>
/// One exit marker on a map: the world center of its warp tiles or warp area and the destination map.
/// </summary>
/// <param name="Position">The world center of the exit.</param>
/// <param name="TargetMap">The destination map identity.</param>
public readonly record struct MinimapExit(WorldPosition Position, MapId TargetMap);
