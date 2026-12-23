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
