using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Client.Trade;

/// <summary>One offered stack as the trade window renders it.</summary>
/// <param name="InventorySlot">The zero-based bag slot the offer reserves.</param>
/// <param name="Item">The offered item definition.</param>
/// <param name="Amount">The number of items offered.</param>
public readonly record struct ClientTradeOffer(int InventorySlot, ContentId<ItemDefinition> Item, int Amount);
