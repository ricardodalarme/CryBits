using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>
/// A named spawn point authored on a map.
/// </summary>
/// <param name="Id">The map-local spawn identifier.</param>
/// <param name="Position">The tile the spawn creates the actor on.</param>
/// <param name="Facing">The facing direction applied to the spawned actor.</param>
/// <param name="Kind">The kind of actor or event the spawn creates.</param>
public readonly record struct SpawnPoint(int Id, TilePosition Position, Direction Facing, SpawnKind Kind);
