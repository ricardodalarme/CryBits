using System.Collections.Concurrent;
using CryBits.Gameplay.Server.History;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Saving;

/// <summary>
/// The simulation's in-memory item history port on the server.
/// </summary>
/// <remarks>
/// The tick thread calls <see cref="TryRecord"/>, which only appends to a bounded lock-free queue; the
/// <see cref="ItemHistoryWriter"/> drains it off the tick. When the queue is saturated, new facts are
/// rejected and counted in <see cref="DroppedCount"/> so a stalled database can never exhaust server memory.
/// </remarks>
public sealed class ServerItemHistoryJournal : IItemHistoryJournal
{
    /// <summary>The default maximum number of facts queued in memory.</summary>
    public const int DefaultCapacity = 65_536;

    private readonly ConcurrentQueue<TracedFact> _queue = new();
    private readonly ILogger<ServerItemHistoryJournal> _logger;
    private int _count;
    private long _dropped;

    /// <summary>Creates a bounded in-memory item history journal.</summary>
    /// <param name="capacity">The maximum number of queued facts before new facts are dropped.</param>
    /// <param name="logger">The logger for saturation warnings, or <see langword="null"/> for a null logger.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public ServerItemHistoryJournal(int capacity = DefaultCapacity, ILogger<ServerItemHistoryJournal>? logger = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Capacity = capacity;
        _logger = logger ?? NullLogger<ServerItemHistoryJournal>.Instance;
    }

    /// <summary>Optional O(1) trace resolver wired by <see cref="ItemHistoryWriter"/> so traces stay causally ordered.</summary>
    internal Func<ItemHistoryFact, Guid>? TraceResolver { get; set; }

    /// <summary>The maximum number of facts held in memory at once.</summary>
    public int Capacity { get; }

    /// <summary>The number of facts accepted but not yet drained by the writer.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>The total number of valid facts dropped because the queue was at <see cref="Capacity"/>.</summary>
    public long DroppedCount => Volatile.Read(ref _dropped);

    /// <inheritdoc />
    public bool TryRecord(in ItemHistoryFact fact)
    {
        if (fact.Character.IsEmpty || fact.Item.IsEmpty || fact.Amount <= 0)
        {
            return false;
        }

        if (Interlocked.Increment(ref _count) > Capacity)
        {
            Interlocked.Decrement(ref _count);
            var dropped = Interlocked.Increment(ref _dropped);
            if (dropped == 1 || (dropped & (dropped - 1)) == 0)
            {
                _logger.LogWarning(
                    "The item history journal reached its capacity of {Capacity}; {Dropped} fact(s) have been dropped.",
                    Capacity,
                    dropped
                );
            }

            return false;
        }

        var traceId = TraceResolver?.Invoke(fact);
        _queue.Enqueue(new TracedFact(fact, traceId));
        return true;
    }

    /// <summary>Drains up to a bounded number of facts in arrival order.</summary>
    /// <param name="destination">The list to append to.</param>
    /// <param name="maximum">The maximum number to take.</param>
    /// <returns>How many facts were taken.</returns>
    public int Drain(ICollection<ItemHistoryFact> destination, int maximum)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var taken = 0;
        while (taken < maximum && _queue.TryDequeue(out var entry))
        {
            Interlocked.Decrement(ref _count);
            destination.Add(entry.Fact);
            taken++;
        }

        return taken;
    }

    /// <summary>Drains up to a bounded number of facts with their pre-assigned causal traces.</summary>
    internal int DrainTraced(ICollection<TracedFact> destination, int maximum)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var taken = 0;
        while (taken < maximum && _queue.TryDequeue(out var entry))
        {
            Interlocked.Decrement(ref _count);
            destination.Add(entry);
            taken++;
        }

        return taken;
    }

    internal readonly record struct TracedFact(ItemHistoryFact Fact, Guid? TraceId);
}
