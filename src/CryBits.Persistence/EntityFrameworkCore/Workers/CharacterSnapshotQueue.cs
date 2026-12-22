namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// A bounded priority queue that keeps at most one pending snapshot per character.
/// </summary>
/// <remarks>
/// <para>
/// A newer snapshot for a character replaces the pending one, keeping the highest urgency seen, so a
/// busy character costs one write instead of one per tick. When the bound is reached the oldest
/// lowest-priority item is dropped: a periodic checkpoint is always less valuable than a disconnect.
/// </para>
/// <para>
/// The queue is thread-safe. It only holds immutable items and never runs provider code.
/// </para>
/// </remarks>
internal sealed class CharacterSnapshotQueue
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, LinkedListNode<CharacterSnapshotWorkItem>> _pending = [];
    private readonly LinkedList<CharacterSnapshotWorkItem> _shutdown = new();
    private readonly LinkedList<CharacterSnapshotWorkItem> _disconnect = new();
    private readonly LinkedList<CharacterSnapshotWorkItem> _dirty = new();
    private readonly LinkedList<CharacterSnapshotWorkItem> _periodic = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly int _capacity;
    private bool _isCompleted;

    /// <summary>Creates a queue with a hard bound.</summary>
    /// <param name="capacity">The maximum number of pending characters. Must be positive.</param>
    public CharacterSnapshotQueue(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
    }

    /// <summary>The number of characters with a pending snapshot.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _pending.Count;
            }
        }
    }

    /// <summary>Enqueues or replaces a character's pending snapshot.</summary>
    /// <param name="item">The snapshot to queue.</param>
    /// <returns><see langword="true"/> when the item was accepted.</returns>
    public bool TryEnqueue(CharacterSnapshotWorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        lock (_gate)
        {
            if (_isCompleted)
            {
                return false;
            }

            if (_pending.TryGetValue(item.CharacterId, out var existing))
            {
                var merged = item.Priority <= existing.Value.Priority ? item : existing.Value;
                Remove(existing);
                Append(merged);
                _signal.Release();
                return true;
            }

            if (_pending.Count >= _capacity && !TryEvictFor(item.Priority))
            {
                return false;
            }

            Append(item);
            _signal.Release();
            return true;
        }
    }

    /// <summary>Whether a snapshot of the character is waiting.</summary>
    /// <param name="characterId">The character identity.</param>
    public bool Contains(Guid characterId)
    {
        lock (_gate)
        {
            return _pending.ContainsKey(characterId);
        }
    }

    /// <summary>Drops one character's pending snapshot, if there is one.</summary>
    /// <param name="characterId">The character identity.</param>
    public void Discard(Guid characterId)
    {
        lock (_gate)
        {
            if (_pending.TryGetValue(characterId, out var node))
            {
                Remove(node);
            }
        }
    }

    /// <summary>Takes the highest-priority pending snapshot.</summary>
    /// <param name="item">The dequeued snapshot, or <see langword="null"/> when empty.</param>
    /// <returns><see langword="true"/> when an item was dequeued.</returns>
    public bool TryDequeue(out CharacterSnapshotWorkItem? item)
    {
        lock (_gate)
        {
            var node = _shutdown.First ?? _disconnect.First ?? _dirty.First ?? _periodic.First;
            if (node is null)
            {
                item = null;
                return false;
            }

            item = node.Value;
            Remove(node);
            return true;
        }
    }

    /// <summary>Waits until a snapshot is enqueued, the queue completes, or the timeout elapses.</summary>
    /// <param name="timeout">How long to wait.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when there may be something to take.</returns>
    /// <remarks>
    /// Waiting takes nothing out. The consumer dequeues under its own lock, so a snapshot is never outside
    /// both the queue and the consumer's bookkeeping, where a shutdown flush would not see it.
    /// </remarks>
    public Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        _signal.WaitAsync(timeout, cancellationToken);

    /// <summary>Returns <see langword="true"/> when the queue no longer accepts items.</summary>
    public bool IsCompleted
    {
        get
        {
            lock (_gate)
            {
                return _isCompleted;
            }
        }
    }

    /// <summary>Ends the current wait so the consumer looks for work again.</summary>
    public void Wake() => _signal.Release();

    /// <summary>Stops accepting new items; queued items can still be drained.</summary>
    public void Complete()
    {
        lock (_gate)
        {
            _isCompleted = true;
        }

        _signal.Release();
    }

    /// <summary>Drops every pending item.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _shutdown.Clear();
            _disconnect.Clear();
            _dirty.Clear();
            _periodic.Clear();
            _pending.Clear();
        }
    }

    private void Append(CharacterSnapshotWorkItem item)
    {
        var list = ListOf(item.Priority);
        var node = list.AddLast(item);
        _pending[item.CharacterId] = node;
    }

    private void Remove(LinkedListNode<CharacterSnapshotWorkItem> node)
    {
        _pending.Remove(node.Value.CharacterId);
        ListOf(node.Value.Priority).Remove(node);
    }

    private LinkedList<CharacterSnapshotWorkItem> ListOf(CharacterSnapshotPriority priority) =>
        priority switch
        {
            CharacterSnapshotPriority.Shutdown => _shutdown,
            CharacterSnapshotPriority.Disconnect => _disconnect,
            CharacterSnapshotPriority.Dirty => _dirty,
            _ => _periodic,
        };

    /// <summary>Evicts the lowest-priority item the incoming item outranks.</summary>
    /// <remarks>
    /// The periodic list is examined first, then dirty, then disconnect, so a full Dirty queue still
    /// accepts a Shutdown or a Disconnect instead of rejecting the most urgent write.
    /// </remarks>
    private bool TryEvictFor(CharacterSnapshotPriority incoming)
    {
        var node =
            incoming < CharacterSnapshotPriority.Periodic && _periodic.First is not null
                ? _periodic.First
                : incoming < CharacterSnapshotPriority.Dirty && _dirty.First is not null
                    ? _dirty.First
                    : incoming < CharacterSnapshotPriority.Disconnect && _disconnect.First is not null
                        ? _disconnect.First
                        : null;

        if (node is null)
        {
            return false;
        }

        Remove(node);
        return true;
    }
}
