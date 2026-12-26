using System.Runtime.CompilerServices;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>
/// One offered stack as the trade window shows it.
/// </summary>
/// <remarks>
/// The snapshot names the inventory slot and the exact item it held, so a client can display the offer
/// without resolving the slot again and a changed stack is visible as an offer removal.
/// </remarks>
/// <param name="InventorySlot">The zero-based inventory slot the offer reserves.</param>
/// <param name="Item">The item definition identity the slot held when the offer was made.</param>
/// <param name="Amount">The number of items offered; positive.</param>
public readonly record struct TradeOfferSnapshot(int InventorySlot, Guid Item, int Amount);

/// <summary>The inline offer storage of a <see cref="Trade.TradeUpdatedEvent"/>.</summary>
[InlineArray(Trade.TradeUpdatedEvent.MaxOffersPerSide)]
public struct TradeOfferList
{
    private TradeOfferSnapshot _element0;
}
