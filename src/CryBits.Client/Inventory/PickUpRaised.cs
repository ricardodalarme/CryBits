using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Inventory;

/// <summary>A character picked something up.</summary>
public sealed record PickUpRaised : ClientEvent
{
    /// <summary>Creates a pickup event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">Who picked something up.</param>
    /// <returns>The event.</returns>
    public static PickUpRaised Create(ulong serverTick, EntityKey entity) =>
        new() { ServerTick = serverTick, Subject = entity };
}
