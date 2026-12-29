using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Maps.Areas;

/// <summary>
/// A destination tile on another map.
/// </summary>
/// <remarks>
/// The value is a plain struct, so <c>default</c> is representable and carries
/// <see cref="MapId.Empty"/>, <see cref="TilePosition.Zero"/>, and <see cref="Direction.None"/>. It is
/// not a sentinel: absence is expressed by a <see langword="null"/> <c>WarpTarget?</c>, and W2-D
/// rejects a destination whose map identity is empty. A stored <c>default</c> target therefore
/// survives construction and is caught by validation instead of being silently discarded.
/// </remarks>
/// <param name="Map">The destination map.</param>
/// <param name="Position">The destination tile.</param>
/// <param name="Facing">The facing direction applied after the warp.</param>
public readonly record struct WarpTarget(MapId Map, TilePosition Position, Direction Facing);
