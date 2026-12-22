using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Contracts.Events;

/// <summary>
/// A fact: an entity left the world.
/// </summary>
/// <remarks>
/// A despawn is not a death: a death keeps the entity in the world until it respawns, while a despawn
/// removes it. After this event the handle may be recycled for a different entity, so consumers must
/// not use it past the current phase.
/// </remarks>
/// <param name="Entity">The zone-local handle of the despawned entity.</param>
/// <param name="Tick">The tick at which the entity despawned.</param>
public readonly record struct EntityDespawnedEvent(EntityHandle Entity, Tick Tick);
