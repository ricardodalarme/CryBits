using CryBits.Content.Definitions;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Domain.History;

/// <summary>
/// One item or money change the simulation reports for durable history.
/// </summary>
/// <remarks>
/// The fact is a plain value with no managed references: the tick thread builds it and hands it to the
/// journal, which must only enqueue it for an off-tick writer. It names durable identities, never entity
/// handles, so an entry stays meaningful after the entity is gone.
/// </remarks>
/// <param name="Kind">Whether the item or money was created, moved or destroyed.</param>
/// <param name="Reason">Why the change happened.</param>
/// <param name="Character">The durable identity of the character whose holding changed.</param>
/// <param name="Other">The other character of a trade or pickup, or <see cref="EntityKey.Empty"/>.</param>
/// <param name="Item">The item definition of the stack.</param>
/// <param name="Amount">How many units changed; positive.</param>
/// <param name="Before">The character's count of the item before the change.</param>
/// <param name="After">The character's count of the item after the change.</param>
/// <param name="IsMoney">Whether the item is the game's currency.</param>
/// <param name="Tick">The authoritative tick of the change.</param>
/// <param name="Reference">The trade identity for a trade, or zero.</param>
/// <param name="GroundKey">The ground stack identity for a drop or pickup, or <see cref="EntityKey.Empty"/>.</param>
public readonly record struct ItemHistoryFact(
    ItemHistoryKind Kind,
    ItemHistoryReason Reason,
    EntityKey Character,
    EntityKey Other,
    ContentId<ItemDefinition> Item,
    int Amount,
    int Before,
    int After,
    bool IsMoney,
    Tick Tick,
    ulong Reference,
    EntityKey GroundKey);

/// <summary>The simulation's in-memory port for the item and money history ledger.</summary>
/// <remarks>
/// The simulation calls <see cref="TryRecord"/> on the authoritative tick thread. The implementation must
/// enqueue in memory and never touch a database, block, or mutate the world; a refusal means the fact could
/// not be accepted and must not change gameplay.
/// </remarks>
public interface IItemHistoryJournal
{
    /// <summary>Records one item or money change for durable history.</summary>
    /// <param name="fact">The change; it is copied, never retained by reference.</param>
    /// <returns><see langword="true"/> when the fact was accepted.</returns>
    bool TryRecord(in ItemHistoryFact fact);
}
