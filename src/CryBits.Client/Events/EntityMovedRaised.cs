using CryBits.Core.Ids;

namespace CryBits.Client.Events;

/// <summary>An entity changed tile.</summary>
public sealed record EntityMovedRaised : ClientEvent
{
    /// <summary>Creates an entity-moved event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that moved.</param>
    /// <returns>The event.</returns>
    public static EntityMovedRaised Create(ulong serverTick, EntityKey entity) =>
        new() { ServerTick = serverTick, Subject = entity };
}
