using CryBits.Client.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Client.Shops;

/// <summary>A shop transaction completed.</summary>
public sealed record ShopRaised : ClientEvent
{
    /// <summary>Creates a shop event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that traded with the shop.</param>
    /// <param name="item">The item that changed hands.</param>
    /// <param name="amount">The number of items.</param>
    /// <param name="totalPrice">The total price paid or received.</param>
    /// <param name="bought">Whether the local entity bought (true) or sold (false); carried in Detail.</param>
    /// <returns>The event.</returns>
    public static ShopRaised Create(
        ulong serverTick,
        EntityKey entity,
        ContentId<ItemDefinition> item,
        int amount,
        int totalPrice,
        bool bought = true
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            Amount = amount,
            Price = totalPrice,
            Bought = bought,
            Item = item,
        };

    /// <summary>The number of items.</summary>
    public int Amount { get; init; }

    /// <summary>The total price paid or received.</summary>
    public int Price { get; init; }

    /// <summary>The item that changed hands.</summary>
    public ContentId<ItemDefinition> Item { get; init; }

    /// <summary>Whether the local entity bought rather than sold.</summary>
    public bool Bought { get; init; }
}
