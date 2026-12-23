using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Client.Events;

/// <summary>One party member as the party window renders it.</summary>
/// <param name="Key">The member's durable identity.</param>
/// <param name="Name">The member's display name, or empty when unknown.</param>
/// <param name="Hp">The member's current health.</param>
/// <param name="MaxHp">The member's maximum health.</param>
public readonly record struct ClientPartyMember(EntityKey Key, string Name, int Hp, int MaxHp);

/// <summary>One offered stack as the trade window renders it.</summary>
/// <param name="InventorySlot">The zero-based bag slot the offer reserves.</param>
/// <param name="Item">The offered item definition.</param>
/// <param name="Amount">The number of items offered.</param>
public readonly record struct ClientTradeOffer(int InventorySlot, ContentId<ItemDefinition> Item, int Amount);

/// <summary>The visible trade-state change, as the user interface sees it.</summary>
/// <remarks>
/// This mirrors the contract enum so the event contract stays usable without the simulation contracts.
/// Values are wire data: never renumber an existing member, only append.
/// </remarks>
public enum TradeChangeKind : byte
{
    /// <summary>A trade invitation was sent to the player.</summary>
    Invited = 0,

    /// <summary>A participant changed the offer set.</summary>
    OfferChanged = 1,

    /// <summary>A participant confirmed the current offer version.</summary>
    Confirmed = 2,

    /// <summary>A participant cancelled the trade.</summary>
    Cancelled = 3,

    /// <summary>The invite or the open offer set expired.</summary>
    Expired = 4,

    /// <summary>A death, disconnect, zone change, or restart closed the trade.</summary>
    Closed = 5,
}
