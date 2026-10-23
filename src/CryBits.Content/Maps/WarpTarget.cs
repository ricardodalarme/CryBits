using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>
/// A destination tile on another map.
/// </summary>
/// <param name="Map">The destination map.</param>
/// <param name="Position">The destination tile.</param>
/// <param name="Facing">The facing direction applied after the warp.</param>
public readonly record struct WarpTarget(MapId Map, TilePosition Position, Direction Facing);
