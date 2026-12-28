using CryBits.Gameplay.Server.Trade;

namespace CryBits.Server.Tests.Setup;

/// <summary>
/// The bounded in-memory trade journal tests use when they need a journal that refuses a commit instead of
/// dropping it.
/// </summary>
/// <remarks>
/// <see cref="TradeRegistry"/> requires a journal because a committed trade is a durable fact: the inventory
/// transfer and the record of it must not diverge. The composed server uses the durable outbox; a test uses
/// this bounded queue when it wants the refusal path.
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
