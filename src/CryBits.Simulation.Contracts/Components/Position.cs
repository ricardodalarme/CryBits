using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The authoritative placement of an entity.
/// </summary>
/// <remarks>
/// <see cref="Tile"/> and <see cref="World"/> are two views of the same placement: the tile is the
/// collision cell and the world position is the sub-tile offset. Both are kept so that hot paths never
/// convert between them per tick.
/// </remarks>
/// <param name="Map">The map the entity is currently placed on.</param>
/// <param name="Tile">The tile the entity occupies.</param>
/// <param name="World">The sub-tile world position of the entity.</param>
/// <param name="Facing">The direction the entity is facing.</param>
public readonly record struct Position(
    MapId Map,
    TilePosition Tile,
    WorldPosition World,
    Direction Facing);
