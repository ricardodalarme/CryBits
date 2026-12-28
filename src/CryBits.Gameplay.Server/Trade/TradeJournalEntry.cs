using System.Collections.Immutable;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Server.Trade;

/// <summary>
/// The durability record of one committed trade.
/// </summary>
/// <remarks>
/// <para>
/// The entry carries both resulting inventories instead of an operation list. A journal implementation can
/// therefore persist the exact post-commit state of both characters without replaying the offer list,
/// and a recovery path can verify that the entry conserves the items the offers named.
/// </para>
/// <para>
/// The record is immutable, so it can cross a thread boundary and be queued by a
/// persistence worker without a copy of a mutable buffer.
/// </para>
/// </remarks>
/// <param name="Trade">The trade identity.</param>
/// <param name="Tick">The tick at which the trade committed.</param>
/// <param name="ParticipantA">The durable identity of the first participant.</param>
/// <param name="ParticipantB">The durable identity of the second participant.</param>
/// <param name="InventoryA">The first participant's inventory after the transfer.</param>
/// <param name="InventoryB">The second participant's inventory after the transfer.</param>
public readonly record struct TradeJournalEntry(
    TradeId Trade,
    Tick Tick,
    EntityKey ParticipantA,
    EntityKey ParticipantB,
    InventoryState InventoryA,
    InventoryState InventoryB
)
{
    /// <summary>The first participant's equipment at the commit, or <see langword="null"/> when it has none.</summary>
    /// <remarks>Saved with the inventory, so an item equipped earlier in the tick is neither lost nor doubled.</remarks>
    public EquipmentState? EquipmentA { get; init; }

    /// <summary>The second participant's equipment at the commit, or <see langword="null"/> when it has none.</summary>
    public EquipmentState? EquipmentB { get; init; }

    /// <summary>The history facts of the trade, both sides, or empty when history is off.</summary>
    /// <remarks>A journal whose <see cref="ITradeJournal.StoresHistory"/> is set writes them with the two saves.</remarks>
    public ImmutableArray<ItemHistoryFact> History { get; init; } = [];
}
