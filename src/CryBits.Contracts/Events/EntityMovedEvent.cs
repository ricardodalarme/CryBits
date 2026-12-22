using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;

namespace CryBits.Simulation.Contracts.Events;

/// <summary>
/// A fact: an entity completed a step from one tile to another.
/// </summary>
/// <remarks>
/// The event is emitted when the step commits, not while it is in flight. <paramref name="World"/> is
/// the position the entity occupies at the end of the step, so a consumer never has to recompute it.
/// </remarks>
/// <param name="Entity">The zone-local handle of the moving entity.</param>
/// <param name="From">The tile the entity left.</param>
/// <param name="To">The tile the entity now occupies.</param>
/// <param name="World">The world position the entity occupies after the step.</param>
/// <param name="Facing">The direction the entity faces after the step.</param>
/// <param name="Tick">The tick at which the step completed.</param>
public readonly record struct EntityMovedEvent(
    EntityHandle Entity,
    TilePosition From,
    TilePosition To,
    WorldPosition World,
    Direction Facing,
    Tick Tick);
