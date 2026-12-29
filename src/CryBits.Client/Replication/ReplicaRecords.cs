using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Client.Replication;

/// <summary>
/// A spawn record for the presentation replica.
/// </summary>
/// <remarks>
/// A spawn is all-or-nothing: the replica either creates the entity from a usable component set or
/// drops the whole record. It never creates a partially initialized entity.
/// </remarks>
/// <param name="Id">The session-scoped wire alias of the entity.</param>
/// <param name="Key">The durable identity of the entity.</param>
/// <param name="Kind">What the entity represents.</param>
/// <param name="Components">The components the spawn carries.</param>
public readonly record struct ReplicaSpawn(
    WireEntityId Id,
    EntityKey Key,
    EntityKind Kind,
    ReplicaComponentSet Components
);

/// <summary>
/// An update record for the presentation replica.
/// </summary>
/// <param name="Id">The session-scoped wire alias of the entity.</param>
/// <param name="Components">The components that changed.</param>
/// <remarks>
/// An update for an alias the replica does not hold is a protocol violation: the replica drops the
/// whole snapshot and asks for a keyframe instead of inventing an entity.
/// </remarks>
public readonly record struct ReplicaUpdate(WireEntityId Id, ReplicaComponentSet Components);

/// <summary>
/// A despawn record for the presentation replica.
/// </summary>
/// <param name="Id">The session-scoped wire alias that left the world.</param>
public readonly record struct ReplicaDespawn(WireEntityId Id);
