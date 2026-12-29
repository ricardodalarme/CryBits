using CryBits.Core.Ids;

namespace CryBits.Client.Events;

/// <summary>An entity appeared in the replica.</summary>
public sealed record EntitySpawnedRaised : ClientEvent
{
    /// <summary>Creates an entity-spawned event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that appeared.</param>
    /// <returns>The event.</returns>
    public static EntitySpawnedRaised Create(ulong serverTick, EntityKey entity) =>
        new() { ServerTick = serverTick, Subject = entity };
}
