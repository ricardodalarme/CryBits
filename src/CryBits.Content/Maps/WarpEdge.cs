using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>
/// One directed warp edge of a map's warp graph.
/// </summary>
/// <param name="From">The tile that triggers the warp.</param>
/// <param name="Target">The destination of the warp.</param>
public readonly record struct WarpEdge(TilePosition From, WarpTarget Target);
