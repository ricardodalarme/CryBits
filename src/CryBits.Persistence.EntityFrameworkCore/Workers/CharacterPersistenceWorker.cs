using CryBits.Core.Results;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// Writes character snapshots off the simulation thread with debouncing and one in-flight save per
/// character.
/// </summary>
/// <remarks>
/// <para>
/// The server enqueues an immutable <see cref="CharacterRecord"/> and never awaits the database. The
/// worker coalesces dirty snapshots inside a debounce window, writes at most one snapshot per character at
/// a time, and gives disconnects and shutdowns priority over routine ticks.
/// </para>
/// <para>
/// A save that loses an optimistic race is reloaded and merged on the safe fields only (last seen and
/// played time); the newer stored state is never overwritten by the stale snapshot. A second loss is
/// reported as <see cref="CharacterPersistenceDisposition.Failed"/> so the caller can decide.
/// </para>
/// <para>
/// The server keeps handing the worker the version it loaded when the character joined, so the worker
/// remembers the version it last wrote per character and rewrites the next snapshot to that version
/// before saving. Without that bookkeeping every save after the first would conflict and the newer
/// document would be discarded.
/// </para>
/// <para>
/// Shutdown calls <see cref="FlushAsync"/>: the worker stops accepting snapshots, makes every pending
/// snapshot due immediately, and waits up to the flush timeout. A save already in flight is allowed to
/// finish, because a character must not be lost to a stop signal.
/// </para>
/// </remarks>
public sealed class CharacterPersistenceWorker
{
    private readonly ICharacterPersistenceGateway _gateway;
    private readonly CharacterPersistenceWorkerOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Action<CharacterPersistenceOutcome>? _observer;
    private readonly CharacterSnapshotQueue _queue;
    private readonly SemaphoreSlim _saveSlots;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, DueSnapshot> _due = [];
    private readonly Dictionary<Guid, CharacterSnapshotWorkItem> _deferred = [];
    private readonly Dictionary<Guid, Task> _inFlight = [];
    private readonly Dictionary<Guid, long> _savedVersions = [];
    private int _isRunning;
    private int _saved;
    private int _failed;

    /// <summary>Creates the worker.</summary>
    /// <param name="gateway">The durable seam the worker writes through.</param>
    /// <param name="options">The tuning, or <see langword="null"/> for the production defaults.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="observer">An optional sink for per-snapshot outcomes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="gateway"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The options are out of range.</exception>
    public CharacterPersistenceWorker(
        ICharacterPersistenceGateway gateway,
        CharacterPersistenceWorkerOptions? options = null,
        TimeProvider? timeProvider = null,
        Action<CharacterPersistenceOutcome>? observer = null)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        _gateway = gateway;
        _options = options ?? new CharacterPersistenceWorkerOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _observer = observer;

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.Capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.MaxConcurrentSaves);
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.Debounce, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.FlushTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.IdlePollInterval, TimeSpan.Zero);

        _queue = new CharacterSnapshotQueue(_options.Capacity);
        _saveSlots = new SemaphoreSlim(_options.MaxConcurrentSaves, _options.MaxConcurrentSaves);
    }

    /// <summary>The number of snapshots this worker has written since it started.</summary>
    public int SavedCount
    {
        get
        {
            lock (_gate)
            {
                return _saved;
            }
        }
    }

    /// <summary>The number of snapshots this worker could not write since it started.</summary>
    public int FailedCount
    {
        get
        {
            lock (_gate)
            {
                return _failed;
            }
        }
    }

    /// <summary>Queues a snapshot for durable storage.</summary>
    /// <param name="snapshot">The immutable record the server captured.</param>
    /// <param name="priority">The urgency of the write.</param>
    /// <returns><see langword="true"/> when the snapshot was accepted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    /// <remarks>This method never blocks on the database and never throws for a full queue.</remarks>
    public bool TryEnqueue(CharacterRecord snapshot, CharacterSnapshotPriority priority)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return TryEnqueue(new CharacterSnapshotWorkItem(snapshot.Id, snapshot, priority));
    }

    /// <summary>Queues a prepared snapshot for durable storage.</summary>
    /// <param name="item">The snapshot to queue.</param>
    /// <returns><see langword="true"/> when the snapshot was accepted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    public bool TryEnqueue(CharacterSnapshotWorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return _queue.TryEnqueue(item);
    }

    /// <summary>Runs the worker until the token is cancelled or the queue is completed and drained.</summary>
    /// <param name="cancellationToken">Stops the worker.</param>
    /// <returns>A task that completes when the loop exits.</returns>
    /// <exception cref="InvalidOperationException">The worker is already running.</exception>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _isRunning, 1) != 0)
        {
            throw new InvalidOperationException("The character persistence worker is already running.");
        }

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                Pump();
                if (_queue.IsCompleted && PendingCount() == 0)
                {
                    return;
                }

                CharacterSnapshotWorkItem? item;
                try
                {
                    item = await _queue
                        .WaitAsync(NextWait(), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (item is not null)
                {
                    Accept(item);
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _isRunning, 0);
        }
    }

    /// <summary>Stops accepting snapshots and writes everything already queued.</summary>
    /// <param name="timeout">The deadline, or <see langword="null"/> for the configured flush timeout.</param>
    /// <param name="cancellationToken">Cancels the wait for the deadline.</param>
    /// <returns>The flush result, including the snapshots that remain at the deadline.</returns>
    public async Task<CharacterPersistenceFlushResult> FlushAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        _queue.Complete();
        var limit = timeout ?? _options.FlushTimeout;
        var deadline = _timeProvider.GetUtcNow() + limit;

        DrainQueueIntoDue();
        Pump();

        while (true)
        {
            Pump();

            var pending = PendingCount();
            if (pending == 0)
            {
                return Snapshot(timedOut: false, pending: 0);
            }

            var remaining = deadline - _timeProvider.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return Snapshot(timedOut: true, pending);
            }

            var wait = remaining < _options.IdlePollInterval ? remaining : _options.IdlePollInterval;
            try
            {
                await Task.Delay(wait, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return Snapshot(timedOut: true, PendingCount());
            }
        }
    }

    private void Accept(CharacterSnapshotWorkItem item)
    {
        lock (_gate)
        {
            if (_inFlight.ContainsKey(item.CharacterId))
            {
                _deferred[item.CharacterId] = Better(_deferred.GetValueOrDefault(item.CharacterId), item);
                return;
            }

            Schedule(item, _timeProvider.GetUtcNow(), debounce: true);
        }
    }

    private void DrainQueueIntoDue()
    {
        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            while (_queue.TryDequeue(out var queued) && queued is not null)
            {
                if (_inFlight.ContainsKey(queued.CharacterId))
                {
                    _deferred[queued.CharacterId] = Better(
                        _deferred.GetValueOrDefault(queued.CharacterId),
                        queued);
                }
                else
                {
                    Schedule(queued, now, debounce: false);
                }
            }

            if (_due.Count == 0)
            {
                return;
            }

            foreach (var characterId in _due.Keys.ToArray())
            {
                _due[characterId] = new DueSnapshot(_due[characterId].Item, now);
            }
        }
    }

    /// <summary>Schedules a snapshot without letting a lower-priority item replace a higher-priority one.</summary>
    /// <param name="item">The incoming snapshot.</param>
    /// <param name="now">The current time.</param>
    /// <param name="debounce">Whether the debounce window applies to the incoming snapshot.</param>
    private void Schedule(CharacterSnapshotWorkItem item, DateTimeOffset now, bool debounce)
    {
        if (_due.TryGetValue(item.CharacterId, out var existing) && existing.Item is not null)
        {
            if (!ReferenceEquals(Better(existing.Item, item), item))
            {
                if (!debounce)
                {
                    _due[item.CharacterId] = new DueSnapshot(existing.Item, now);
                }

                return;
            }
        }

        var dueAt = debounce && item.Priority > CharacterSnapshotPriority.Disconnect
            ? now + _options.Debounce
            : now;
        _due[item.CharacterId] = new DueSnapshot(item, dueAt);
    }

    private void Pump()
    {
        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            List<CharacterSnapshotWorkItem>? ready = null;
            foreach (var (characterId, due) in _due)
            {
                if (due.DueAt > now || _inFlight.ContainsKey(characterId))
                {
                    continue;
                }

                if (!_saveSlots.Wait(0))
                {
                    break;
                }

                ready ??= [];
                ready.Add(due.Item);
            }

            if (ready is null)
            {
                return;
            }

            foreach (var item in ready)
            {
                _due.Remove(item.CharacterId);
                _inFlight[item.CharacterId] = Task.Run(
                    () => SaveAsync(item),
                    CancellationToken.None);
            }
        }
    }

    private async Task SaveAsync(CharacterSnapshotWorkItem item)
    {
        var disposition = CharacterPersistenceDisposition.Failed;
        Error? error = null;
        long? savedVersion = null;

        try
        {
            try
            {
                var expectedVersion = ExpectedVersion(item);
                var snapshot = item.Snapshot.Version == expectedVersion
                    ? item.Snapshot
                    : item.Snapshot with { Version = expectedVersion };

                var result = await _gateway
                    .SaveAsync(snapshot, expectedVersion, CancellationToken.None)
                    .ConfigureAwait(false);

                if (result.IsSuccess)
                {
                    disposition = CharacterPersistenceDisposition.Saved;
                    savedVersion = result.Value.Version;
                }
                else if (result.Error.Code == PersistenceErrors.Conflict)
                {
                    var merged = await MergeAsync(item).ConfigureAwait(false);
                    if (merged.IsSuccess)
                    {
                        disposition = CharacterPersistenceDisposition.MergedAfterConflict;
                        savedVersion = merged.Value.Version;
                    }
                    else
                    {
                        error = merged.Error;
                    }
                }
                else
                {
                    error = result.Error;
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                error = PersistenceErrors.UnavailableError(
                    $"Writing character {item.CharacterId} failed: {exception.Message}");
            }
        }
        finally
        {
            lock (_gate)
            {
                _inFlight.Remove(item.CharacterId);
                if (savedVersion is { } version)
                {
                    _savedVersions[item.CharacterId] = version;
                }

                if (disposition == CharacterPersistenceDisposition.Failed)
                {
                    _failed++;
                }
                else
                {
                    _saved++;
                }

                if (_deferred.Remove(item.CharacterId, out var deferred))
                {
                    _due[item.CharacterId] = new DueSnapshot(deferred, _timeProvider.GetUtcNow());
                }
            }

            _saveSlots.Release();
        }

        _observer?.Invoke(new CharacterPersistenceOutcome(item.CharacterId, disposition, error));
    }

    /// <summary>Returns the version the next write must use for a character.</summary>
    /// <param name="item">The snapshot the server captured.</param>
    /// <returns>The higher of the snapshot version and the last version this worker wrote.</returns>
    /// <remarks>
    /// The server keeps its session version until the character leaves, so the tracked version is the
    /// one that advances. Using the higher of the two also respects a snapshot from another writer that
    /// already moved the row forward.
    /// </remarks>
    private long ExpectedVersion(CharacterSnapshotWorkItem item)
    {
        lock (_gate)
        {
            return _savedVersions.TryGetValue(item.CharacterId, out var version)
                && version > item.Snapshot.Version
                    ? version
                    : item.Snapshot.Version;
        }
    }

    private async Task<Result<CharacterRecord>> MergeAsync(CharacterSnapshotWorkItem item)
    {
        var loaded = await _gateway
            .LoadAsync(item.CharacterId, CancellationToken.None)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        var current = loaded.Value;
        var pending = item.Snapshot;

        var playedTicks = Math.Max(current.State.PlayedTicks, pending.State.PlayedTicks);
        var lastSeenAt = Latest(
            current.LastSeenAt,
            pending.LastSeenAt,
            pending.State.LastSeenAt);
        var updatedAt = pending.UpdatedAt > current.UpdatedAt ? pending.UpdatedAt : current.UpdatedAt;

        var state = current.State with { PlayedTicks = playedTicks };
        if (lastSeenAt is not null)
        {
            state = state with { LastSeenAt = lastSeenAt.Value };
        }

        var merged = current.WithState(state, current.ContentRevision, updatedAt, lastSeenAt);
        return await _gateway
            .SaveAsync(merged, current.Version, CancellationToken.None)
            .ConfigureAwait(false);
    }

    private TimeSpan NextWait()
    {
        lock (_gate)
        {
            if (_due.Count == 0)
            {
                return _options.IdlePollInterval;
            }

            var now = _timeProvider.GetUtcNow();
            var earliest = _due.Values.Min(due => due.DueAt);
            if (earliest <= now)
            {
                // Pump already started everything it could; a due item that remains is waiting for a
                // free save slot, so back off instead of spinning the loop.
                return _options.IdlePollInterval;
            }

            var wait = earliest - now;
            return wait < _options.IdlePollInterval ? wait : _options.IdlePollInterval;
        }
    }

    private int PendingCount()
    {
        lock (_gate)
        {
            return _due.Count + _deferred.Count + _inFlight.Count + _queue.Count;
        }
    }

    private CharacterPersistenceFlushResult Snapshot(bool timedOut, int pending)
    {
        lock (_gate)
        {
            return new CharacterPersistenceFlushResult(_saved, _failed, pending, timedOut);
        }
    }

    private static CharacterSnapshotWorkItem Better(
        CharacterSnapshotWorkItem? existing,
        CharacterSnapshotWorkItem incoming) =>
        existing is null || incoming.Priority <= existing.Priority ? incoming : existing;

    private static DateTimeOffset? Latest(params DateTimeOffset?[] values)
    {
        DateTimeOffset? latest = null;
        foreach (var value in values)
        {
            if (value is not null && (latest is null || value.Value > latest.Value))
            {
                latest = value;
            }
        }

        return latest;
    }

    private readonly record struct DueSnapshot(CharacterSnapshotWorkItem Item, DateTimeOffset DueAt);
}
