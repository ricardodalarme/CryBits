namespace CryBits.Simulation.Domain.Trade;

/// <summary>
/// The durability port of a trade commit.
/// </summary>
/// <remarks>
/// <para>
/// The simulation owns this interface; the server implements it. The registry calls
/// <see cref="TryRecord"/> on the authoritative tick thread, after it has validated both inventories and
/// before it writes either of them. The implementation must be an in-memory outbox enqueue: it must not
/// perform database I/O, block, or mutate the world. Returning <see langword="false"/> means the record
/// could not be accepted, and the registry then cancels the trade without moving a single item.
/// </para>
/// <para>
/// Recording before the write is what makes "journal failure means not committed" true: a rejected record
/// leaves both inventories untouched, and an accepted record always precedes the two inventory writes of
/// the same tick, so no committed trade is ever missing from the journal.
/// </para>
/// </remarks>
public interface ITradeJournal
{
    /// <summary>Attempts to record one committed trade for durable delivery.</summary>
    /// <param name="entry">The trade to record. It is copied, never retained by reference.</param>
    /// <returns><see langword="true"/> when the record was accepted.</returns>
    bool TryRecord(in TradeJournalEntry entry);

    /// <summary>Reports whether an accepted trade has reached durable storage.</summary>
    /// <param name="trade">The trade identity passed to <see cref="TryRecord"/>.</param>
    /// <returns>
    /// <see langword="true"/> when clients may be told the trade completed; <see langword="false"/> while an
    /// asynchronous store still owns the pair or is retrying it.
    /// </returns>
    /// <remarks>
    /// An in-memory or synchronously durable journal records the pair when <see cref="TryRecord"/> returns,
    /// so its default answer is <see langword="true"/> and the commit fact is emitted on the same tick. A
    /// server whose worker writes off the tick thread returns <see langword="false"/> until the worker
    /// reports the pair stored, which is what keeps "trade complete" behind durable storage without making
    /// the tick wait on a database.
    /// </remarks>
    bool IsStored(TradeId trade) => true;

    /// <summary>
    /// Whether this journal writes <see cref="TradeJournalEntry.History"/> itself, together with the two
    /// characters. Otherwise the trade system reports those facts to the history journal.
    /// </summary>
    bool StoresHistory => false;
}
