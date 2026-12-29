using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Server.Trade;

/// <summary>
/// One offered stack of a trade session.
/// </summary>
/// <remarks>
/// The offer names the exact inventory slot and the item the slot held when the offer was made, so the
/// commit can reject a slot that changed after the offer instead of transferring a different stack.
/// Offering a part of a stack reserves the whole slot: a slot is the unit of reservation, which keeps
/// drop, sale, equip, and pickup from reaching into an offered stack.
/// </remarks>
/// <param name="Slot">The zero-based inventory slot the offer reserves.</param>
/// <param name="Item">The item the slot held when the offer was made.</param>
/// <param name="Amount">The number of items offered; positive and never more than the stack held.</param>
public readonly record struct TradeOffer(int Slot, ContentId<ItemDefinition> Item, int Amount)
{
    /// <summary>Gets a value indicating whether this offer names a real slot and amount.</summary>
    public bool IsEmpty => Item.IsEmpty || Amount <= 0;
}
