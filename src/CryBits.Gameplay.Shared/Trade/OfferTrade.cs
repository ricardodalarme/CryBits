using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>Offer items in a trade.</summary>
/// <param name="Target">The target.</param>
/// <param name="InventorySlot">The inventory slot.</param>
/// <param name="Amount">The amount.</param>
[Command("rpg.trade_offer")]
public readonly partial record struct OfferTrade(EntityHandle Target, int InventorySlot, int Amount) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Required(Target, nameof(Target));
        CommandGuard.Slot(InventorySlot, InventoryState.Capacity, nameof(InventorySlot));
        CommandGuard.Amount(Amount, nameof(Amount));
    }
}
