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
}
