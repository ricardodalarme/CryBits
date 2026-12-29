using CryBits.Client.Events;
using CryBits.Content.Definitions.Shops;
using CryBits.Core.Ids;

namespace CryBits.Client.Shops;

/// <summary>A shop opened for the local player.</summary>
public sealed record ShopOpenedRaised : ClientEvent
{
    /// <summary>Creates a shop-opened event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player the shop opened for.</param>
    /// <param name="shop">The shop.</param>
    /// <returns>The event.</returns>
    public static ShopOpenedRaised Create(ulong serverTick, EntityKey entity, ContentId<ShopDefinition> shop) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            ShopId = shop,
        };

    /// <summary>The shop.</summary>
    public ContentId<ShopDefinition> ShopId { get; init; }
}
