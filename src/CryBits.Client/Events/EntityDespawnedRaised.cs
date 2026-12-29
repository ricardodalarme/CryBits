using CryBits.Core.Ids;

namespace CryBits.Client.Events;

/// <summary>An entity left the replica.</summary>
public sealed record EntityDespawnedRaised : ClientEvent
{
    /// <summary>Creates an entity-despawned event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that left.</param>
    /// <returns>The event.</returns>
    public static EntityDespawnedRaised Create(ulong serverTick, EntityKey entity) =>
        new() { ServerTick = serverTick, Subject = entity };
}
