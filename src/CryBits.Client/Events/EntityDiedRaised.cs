using CryBits.Core.Ids;

namespace CryBits.Client.Events;

/// <summary>An entity died.</summary>
public sealed record EntityDiedRaised : ClientEvent
{
    /// <summary>Creates an entity-died event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that died.</param>
    /// <param name="killer">The entity that killed it, or <see cref="EntityKey.Empty"/>.</param>
    /// <returns>The event.</returns>
    public static EntityDiedRaised Create(ulong serverTick, EntityKey entity, EntityKey killer) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            Target = killer,
        };
}
