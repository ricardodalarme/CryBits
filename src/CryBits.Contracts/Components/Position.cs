using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The authoritative placement of an entity.
/// </summary>
/// <param name="Map">The map the entity is currently placed on.</param>
/// <param name="World">The centre of the entity's feet box in world units.</param>
/// <param name="Facing">The direction the entity is facing.</param>
public readonly record struct Position(MapId Map, WorldPosition World, Direction Facing)
{
    /// <summary>Gets the tile that contains <see cref="World"/>.</summary>
    public TilePosition Tile => World.ToTile();
}
