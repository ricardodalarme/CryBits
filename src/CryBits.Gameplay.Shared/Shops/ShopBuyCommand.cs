using CryBits.Contracts.Common;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Shops;

/// <summary>
/// A request to buy an item from an open shop.
/// </summary>
/// <remarks>
/// The shop system checks that the shop is open, that it lists the item, that the stock and currency
/// allow the purchase, and that the inventory has room. The price is never supplied by the client.
/// </remarks>
public readonly record struct ShopBuyCommand
{
    /// <summary>Creates a shop purchase request.</summary>
    /// <param name="actor">The entity that buys the item.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="shop">The shop definition the entity has open; must not be empty.</param>
    /// <param name="item">The item definition to buy; must not be empty.</param>
    /// <param name="amount">The number of items to buy; must be positive.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, <paramref name="shop"/> or <paramref name="item"/> is empty, or
    /// <paramref name="amount"/> is zero or negative.
    /// </exception>
    public ShopBuyCommand(
        EntityHandle actor,
        uint sequence,
        ContentId<ShopDefinition> shop,
        ContentId<ItemDefinition> item,
        int amount)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.NonEmpty(shop, nameof(shop));
        CommandGuard.NonEmpty(item, nameof(item));
        CommandGuard.Amount(amount, nameof(amount));

        Actor = actor;
        Sequence = sequence;
        Shop = shop;
        Item = item;
        Amount = amount;
    }

    /// <summary>Gets the entity that buys the item.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the shop definition the entity has open.</summary>
    public ContentId<ShopDefinition> Shop { get; }

    /// <summary>Gets the item definition to buy.</summary>
    public ContentId<ItemDefinition> Item { get; }

    /// <summary>Gets the number of items to buy.</summary>
    public int Amount { get; }
}
