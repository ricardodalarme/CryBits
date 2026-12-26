using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>Offer items in a trade.</summary>
/// <param name="Target">The target.</param>
/// <param name="InventorySlot">The inventory slot.</param>
/// <param name="Amount">The amount.</param>
[Command("rpg.trade_offer")]
public readonly partial record struct OfferTrade(EntityHandle Target, int InventorySlot, int Amount);
