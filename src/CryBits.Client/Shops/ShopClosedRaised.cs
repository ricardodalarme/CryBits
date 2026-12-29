using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Shops;

/// <summary>The server closed the local player's shop.</summary>
public sealed record ShopClosedRaised : ClientEvent
{
    /// <summary>Creates a shop-closed event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player whose shop closed.</param>
    /// <returns>The event.</returns>
    public static ShopClosedRaised Create(ulong serverTick, EntityKey entity) =>
        new() { ServerTick = serverTick, Subject = entity };
}
