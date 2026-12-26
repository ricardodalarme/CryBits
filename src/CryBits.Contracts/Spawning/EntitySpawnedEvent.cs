using CryBits.Contracts.Common;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Contracts.Spawning;

/// <summary>
/// A fact: an entity entered the world.
/// </summary>
/// <remarks>
/// The event carries both identities because they serve different audiences. <paramref name="Entity"/>
/// is the zone-local handle the simulation uses, while <paramref name="Key"/> is the durable identity a
/// client keeps across reconnects and zone transfers.
/// </remarks>
/// <param name="Entity">The zone-local handle of the spawned entity.</param>
/// <param name="Key">The durable identity of the spawned entity.</param>
/// <param name="Kind">What the entity represents.</param>
/// <param name="Tick">The tick at which the entity spawned.</param>
public readonly record struct EntitySpawnedEvent(EntityHandle Entity, EntityKey Key, EntityKind Kind, Tick Tick);
