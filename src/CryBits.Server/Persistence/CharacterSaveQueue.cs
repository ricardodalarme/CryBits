using CryBits.Core.Time;
using CryBits.Persistence.Models;

namespace CryBits.Server.Persistence;

/// <summary>
/// The bounded, prioritized save queue of the tick boundary.
/// </summary>
/// <remarks>
/// <para>
/// The queue holds at most one pending snapshot per character. A newer snapshot for the same character
/// replaces the pending one and keeps the highest urgency seen, so a busy character costs one write instead
/// of one per tick. Disconnect and shutdown snapshots bypass the debounce window; dirty and periodic
/// snapshots wait for it.
/// </para>
/// <para>
/// Debouncing is measured in authoritative ticks, never in wall-clock time: the queue is fed by the tick and
/// a test drives it by advancing the tick. A five-second window at thirty hertz is one hundred and fifty
/// ticks, which is what a production host configures.
/// </para>
/// <para>
/// Nothing accepted is ever dropped. When the bound is reached, a routine snapshot of one more character is
/// refused and the tick offers it again, so a stalled store applies backpressure. A disconnect or shutdown
/// snapshot is the last copy of someone leaving and is accepted over the bound.
/// </para>
/// <para>
/// The queue is single-threaded by contract: it is created, filled, and drained on the tick thread. Only
/// the worker it forwards to is asynchronous.
/// </para>
/// </remarks>
public sealed class CharacterSaveQueue
{
    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, LinkedListNode<Entry>> _pending = [];
    private readonly LinkedList<Entry> _shutdown = new();
    private readonly LinkedList<Entry> _disconnect = new();
    private readonly LinkedList<Entry> _dirty = new();
    private readonly LinkedList<Entry> _periodic = new();
    private readonly int _capacity;
    private readonly int _debounceTicks;

    /// <summary>Creates the queue.</summary>
    /// <param name="capacity">How many characters may wait for a routine save; must be positive.</param>
    /// <param name="debounceTicks">
    /// How many ticks a dirty or periodic snapshot waits before it is due; zero disables debouncing.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
    public CharacterSaveQueue(int capacity, int debounceTicks)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegative(debounceTicks);

        _capacity = capacity;
        _debounceTicks = debounceTicks;
    }

    /// <summary>Whether a snapshot of the character is waiting.</summary>
    /// <param name="characterId">The durable character identity.</param>
    public bool Contains(Guid characterId)
    {
        lock (_sync)
        {
            return _pending.ContainsKey(characterId);
        }
    }

    /// <summary>How many characters may wait for a routine save.</summary>
    public int Capacity => _capacity;

    /// <summary>The debounce window, in ticks.</summary>
    public int DebounceTicks => _debounceTicks;

    /// <summary>The number of characters with a pending snapshot.</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _pending.Count;
            }
        }
    }

    /// <summary>Enqueues a snapshot, replacing any pending snapshot of the same character.</summary>
    /// <param name="record">The record to write.</param>
    /// <param name="priority">The urgency of the write.</param>
    /// <param name="tick">The tick the snapshot was captured at.</param>
    /// <returns><see langword="true"/> when the snapshot is queued.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    public bool TryEnqueue(CharacterRecord record, CharacterSavePriority priority, Tick tick)
    {
        ArgumentNullException.ThrowIfNull(record);

        var dueTick = DueTick(priority, tick);

        return TryAppend(new Entry(record, priority, dueTick), priority);
    }

    /// <summary>Takes back a snapshot the worker refused, due immediately.</summary>
    /// <param name="record">The record to write.</param>
    /// <param name="priority">The urgency of the write.</param>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The snapshot was accepted once, so the bound does not apply. A snapshot of the same character queued
    /// meanwhile is newer and stays. The retry is due on the next tick without a fresh debounce window: the
    /// worker, not the queue, is the slow part.
    /// </remarks>
    public void Requeue(CharacterRecord record, CharacterSavePriority priority)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_sync)
        {
            if (_pending.TryGetValue(record.Id, out var newer))
            {
                var merged = newer.Value.Merge(newer.Value.Record, priority, 0);
                Remove(newer);
                Append(merged);
                return;
            }

            Append(new Entry(record, priority, 0));
        }
    }

    /// <summary>Drops one character's pending snapshot, if there is one.</summary>
    /// <param name="characterId">The durable character identity.</param>
    public void Discard(Guid characterId)
    {
        lock (_sync)
        {
            if (_pending.TryGetValue(characterId, out var node))
            {
                Remove(node);
            }
        }
    }

    /// <summary>Collects every snapshot whose debounce deadline has passed.</summary>
    /// <param name="tick">The current tick.</param>
    /// <param name="destination">The buffer the due snapshots are copied to.</param>
    /// <returns>The number of snapshots collected.</returns>
    /// <remarks>
    /// Snapshots leave in priority order, then in insertion order inside a priority. The queue therefore
    /// never hands a periodic checkpoint to the worker while a disconnect is waiting.
    /// </remarks>
    public int CollectDue(Tick tick, Span<CharacterSaveRequest> destination) =>
        Collect(tick.Value, destination, all: false);

    /// <summary>Collects every pending snapshot regardless of its deadline.</summary>
    /// <param name="destination">The buffer the snapshots are copied to.</param>
    /// <returns>The number of snapshots collected.</returns>
    /// <remarks>This is the shutdown path: every queued snapshot becomes due immediately.</remarks>
    public int CollectAll(Span<CharacterSaveRequest> destination) =>
        Collect(long.MaxValue, destination, all: true);

    /// <summary>Returns the number of pending snapshots of one priority.</summary>
    /// <param name="priority">The priority bucket to count.</param>
    /// <returns>The number of pending snapshots in the bucket.</returns>
    public int CountOf(CharacterSavePriority priority)
    {
        lock (_sync)
        {
            return ListOf(priority).Count;
        }
    }

    /// <summary>Removes every pending snapshot.</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _shutdown.Clear();
            _disconnect.Clear();
            _dirty.Clear();
            _periodic.Clear();
            _pending.Clear();
        }
    }

    /// <summary>Collects up to <c>destination.Length</c> snapshots whose deadline is at most the supplied value.</summary>
    private int Collect(long dueTickInclusive, Span<CharacterSaveRequest> destination, bool all)
    {
        lock (_sync)
        {
            var count = 0;

            for (var bucket = 0; bucket < 4 && count < destination.Length; bucket++)
            {
                var list = bucket switch
                {
                    0 => _shutdown,
                    1 => _disconnect,
                    2 => _dirty,
                    _ => _periodic,
                };

                var node = list.First;

                while (node is not null && count < destination.Length)
                {
                    var next = node.Next;

                    if (all || node.Value.DueTick <= dueTickInclusive)
                    {
                        destination[count++] = new CharacterSaveRequest(node.Value.Record, node.Value.Priority);
                        Remove(node);
                    }

                    node = next;
                }
            }

            return count;
        }
    }

    /// <summary>Computes the tick a snapshot becomes due at.</summary>
    private long DueTick(CharacterSavePriority priority, Tick tick)
    {
        var due = priority is CharacterSavePriority.Shutdown or CharacterSavePriority.Disconnect
            ? tick.Value
            : tick.Value + _debounceTicks;

        return due;
    }

    /// <summary>Appends one entry, coalescing by character and enforcing the bound on routine saves.</summary>
    private bool TryAppend(Entry entry, CharacterSavePriority priority)
    {
        lock (_sync)
        {
            if (_pending.TryGetValue(entry.Record.Id, out var existing))
            {
                var merged = existing.Value.Merge(entry.Record, priority, entry.DueTick);
                Remove(existing);
                Append(merged);
                return true;
            }

            if (_pending.Count >= _capacity && priority > CharacterSavePriority.Disconnect)
            {
                return false;
            }

            Append(entry);
            return true;
        }
    }

    /// <summary>Appends a snapshot and records its node.</summary>
    private void Append(Entry entry)
    {
        var node = ListOf(entry.Priority).AddLast(entry);
        _pending[entry.Record.Id] = node;
    }

    /// <summary>Removes a snapshot node from its bucket and the index.</summary>
    private void Remove(LinkedListNode<Entry> node)
    {
        _pending.Remove(node.Value.Record.Id);

        ListOf(node.Value.Priority).Remove(node);
    }

    /// <summary>Gets the bucket of one priority.</summary>
    private LinkedList<Entry> ListOf(CharacterSavePriority priority) =>
        priority switch
        {
            CharacterSavePriority.Shutdown => _shutdown,
            CharacterSavePriority.Disconnect => _disconnect,
            CharacterSavePriority.Dirty => _dirty,
            _ => _periodic,
        };

    /// <summary>One pending snapshot: payload, urgency, and debounce deadline.</summary>
    /// <param name="Record">The record to write.</param>
    /// <param name="Priority">The urgency of the write.</param>
    /// <param name="DueTick">The tick the snapshot becomes due at.</param>
    private readonly record struct Entry(CharacterRecord Record, CharacterSavePriority Priority, long DueTick)
    {
        /// <summary>Merges a newer snapshot into this one, keeping the higher urgency and the earlier deadline.</summary>
        public Entry Merge(CharacterRecord record, CharacterSavePriority priority, long dueTick)
        {
            var effectivePriority = priority < Priority ? priority : Priority;
            var effectiveDue = dueTick < DueTick ? dueTick : DueTick;

            return new Entry(record, effectivePriority, effectiveDue);
        }
    }
}
