using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;

namespace CryBits.Server.Composition;

/// <summary>
/// The bounded in-memory trade journal the composed server uses until the durable outbox is wired.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="TradeRegistry"/> requires a journal because a committed trade is a durable fact: the inventory
/// transfer and the record of it must not diverge. The durable outbox that owns that transaction is the W6
/// persistence layer, which the composed tick does not drive yet, so the server buffers committed trades in a
/// bounded, ordered queue for the outbox to drain.
/// </para>
/// <para>
/// <b>Capacity is a refusal, not a silent drop.</b> The queue never blocks and never grows without bound; a
/// commit that arrives when it is full is <b>refused</b> — <see cref="TryRecord"/> returns
/// <see langword="false"/>, the trade commit fails and the inventory stays untouched, and
/// <see cref="DroppedCount"/> records it. That is the honest outcome: a trade that cannot be journaled must
/// not be applied, and the count tells an operator the journal is undersized instead of leaving a ledger
/// entry that was never written.
/// </para>
/// <para>
/// The drain owner is the W7-H persistence boundary: it reads <see cref="Drain"/> after the tick, writes the
/// entries in one transaction with the inventory transfer, and then <see cref="Clear"/>s what it persisted.
/// Nothing drains automatically here, and the tick never waits on that owner.
/// </para>
/// </remarks>
public sealed class BoundedTradeJournal : ITradeJournal
{
    /// <summary>The default capacity of the journal.</summary>
    public const int DefaultCapacity = 256;

    private readonly Queue<TradeJournalEntry> _entries;
    private readonly int _capacity;

    /// <summary>Creates the journal.</summary>
    /// <param name="capacity">The bounded capacity, or <see cref="DefaultCapacity"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public BoundedTradeJournal(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        _capacity = capacity;
        _entries = new Queue<TradeJournalEntry>(capacity);
    }

    /// <summary>The number of committed trades the journal accepted since the process started.</summary>
    public long AcceptedCount { get; private set; }

    /// <summary>The number of committed trades the capacity refused since the process started.</summary>
    public long DroppedCount { get; private set; }

    /// <summary>The number of entries waiting for a drain.</summary>
    public int PendingCount => _entries.Count;

    /// <inheritdoc />
    public bool TryRecord(in TradeJournalEntry entry)
    {
        if (_entries.Count >= _capacity)
        {
            DroppedCount++;
            return false;
        }

        _entries.Enqueue(entry);
        AcceptedCount++;
        return true;
    }

    /// <summary>Copies the pending entries in commit order.</summary>
    /// <returns>The pending entries.</returns>
    /// <remarks>
    /// A drain step calls this, durably records what it reads, and then <see cref="Clear"/>s exactly what it
    /// persisted. Nothing drains automatically: the journal is a queue, not a worker.
    /// </remarks>
    public TradeJournalEntry[] Drain()
    {
        var drained = _entries.ToArray();
        _entries.Clear();
        return drained;
    }

    /// <summary>Drops every pending entry.</summary>
    public void Clear() => _entries.Clear();
}

/// <summary>
/// The bounded in-memory party store the composed server uses until the durable outbox is wired.
/// </summary>
/// <remarks>
/// <see cref="PartyRegistry"/> accepts a store so membership changes reach durable storage. The composed
/// server has no outbox driver yet, so the store buffers the writes in a bounded queue exactly like
/// <see cref="BoundedTradeJournal"/> and counts what it refused. Nothing in the tick blocks on it.
/// </remarks>
public sealed class BoundedPartyStore : IPartyStore
{
    /// <summary>The default capacity of the store queue.</summary>
    public const int DefaultCapacity = 1024;

    private readonly Queue<PartyMembershipWrite> _writes;
    private readonly int _capacity;

    /// <summary>Creates the store.</summary>
    /// <param name="capacity">The bounded capacity, or <see cref="DefaultCapacity"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public BoundedPartyStore(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        _capacity = capacity;
        _writes = new Queue<PartyMembershipWrite>(capacity);
    }

    /// <summary>The number of writes the store accepted since the process started.</summary>
    public long AcceptedCount { get; private set; }

    /// <summary>The number of writes the capacity refused since the process started.</summary>
    public long DroppedCount { get; private set; }

    /// <summary>The number of writes waiting for a drain.</summary>
    public int PendingCount => _writes.Count;

    /// <inheritdoc />
    public bool TryQueue(in PartyMembershipWrite write)
    {
        if (_writes.Count >= _capacity)
        {
            DroppedCount++;
            return false;
        }

        _writes.Enqueue(write);
        AcceptedCount++;
        return true;
    }

    /// <summary>Copies the pending writes in mutation order.</summary>
    /// <returns>The pending writes.</returns>
    public PartyMembershipWrite[] Drain()
    {
        var drained = _writes.ToArray();
        _writes.Clear();
        return drained;
    }

    /// <summary>Drops every pending write.</summary>
    public void Clear() => _writes.Clear();
}
