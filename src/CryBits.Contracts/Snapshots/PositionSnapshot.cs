using CryBits.Core.Math;

namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// The replicated placement of an entity.
/// </summary>
/// <remarks>
/// Both coordinate systems travel together so the client never derives one from the other with a
/// rounding rule of its own. <see cref="Direction.None"/> means the entity has no facing yet.
/// </remarks>
/// <param name="Tile">The tile the entity occupies.</param>
/// <param name="World">The sub-tile world position of the entity.</param>
/// <param name="Facing">The direction the entity faces.</param>
public readonly record struct PositionSnapshot(TilePosition Tile, WorldPosition World, Direction Facing);
