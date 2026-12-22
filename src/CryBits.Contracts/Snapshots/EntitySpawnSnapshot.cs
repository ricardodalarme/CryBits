using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Events;

namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// A spawn record: a wire alias was bound to an entity identity.
/// </summary>
/// <remarks>
/// The alias is session-scoped and is what the rest of the snapshot refers to. The durable key is
/// included so a client can keep UI state pinned to an entity across alias changes, reconnects, and zone
/// transfers. A spawn record is also where an alias change is announced.
/// </remarks>
/// <param name="Id">The session-scoped alias of the entity.</param>
/// <param name="Key">The durable identity of the entity.</param>
/// <param name="Kind">What the entity represents.</param>
public readonly record struct EntitySpawnSnapshot(WireEntityId Id, EntityKey Key, EntityKind Kind);
