using System.Collections.Concurrent;
using CryBits.Gameplay.Server.History;

namespace CryBits.Server.Saving;

/// <summary>
/// The simulation's in-memory item history port on the server.
/// </summary>
/// <remarks>
/// The tick thread calls <see cref="TryRecord"/>, which only appends to a lock-free queue; the
/// <see cref="ItemHistoryWriter"/> drains it off the tick. The queue is unbounded so a slow database never
/// drops a fact, and <see cref="Count"/> is exposed for metrics and tests.
/// </remarks>
public sealed class ServerItemHistoryJournal : IItemHistoryJournal
{
    private readonly ConcurrentQueue<ItemHistoryFact> _queue = new();

    /// <summary>The number of facts accepted but not yet drained by the writer.</summary>
    public int Count => _queue.Count;

    /// <inheritdoc />
    public bool TryRecord(in ItemHistoryFact fact)
    {
        if (fact.Character.IsEmpty || fact.Item.IsEmpty || fact.Amount <= 0)
        {
            return false;
        }

        _queue.Enqueue(fact);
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
        while (taken < maximum && _queue.TryDequeue(out var fact))
        {
            destination.Add(fact);
            taken++;
        }

        return taken;
    }
}
