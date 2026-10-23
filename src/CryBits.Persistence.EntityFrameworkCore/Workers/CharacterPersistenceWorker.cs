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
    private readonly object _gate = new();
    private readonly Dictionary<Guid, DueSnapshot> _due = [];
    private readonly Dictionary<Guid, CharacterSnapshotWorkItem> _deferred = [];
    private readonly Dictionary<Guid, Task> _inFlight = [];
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
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.Debounce, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.FlushTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.IdlePollInterval, TimeSpan.Zero);

        _queue = new CharacterSnapshotQueue(_options.Capacity);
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

            var dueAt = item.Priority <= CharacterSnapshotPriority.Disconnect
                ? _timeProvider.GetUtcNow()
                : _timeProvider.GetUtcNow() + _options.Debounce;
            _due[item.CharacterId] = new DueSnapshot(item, dueAt);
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
                    _due[queued.CharacterId] = new DueSnapshot(queued, now);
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

        try
        {
            var result = await _gateway
                .SaveAsync(item.Snapshot, item.Snapshot.Version, CancellationToken.None)
                .ConfigureAwait(false);

            if (result.IsSuccess)
            {
                disposition = CharacterPersistenceDisposition.Saved;
            }
            else if (result.Error.Code == PersistenceErrors.Conflict)
            {
                var merged = await MergeAsync(item).ConfigureAwait(false);
                if (merged.IsSuccess)
                {
                    disposition = CharacterPersistenceDisposition.MergedAfterConflict;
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

        lock (_gate)
        {
            _inFlight.Remove(item.CharacterId);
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

        _observer?.Invoke(new CharacterPersistenceOutcome(item.CharacterId, disposition, error));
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
            var wait = earliest - now;
            if (wait < TimeSpan.Zero)
            {
                return TimeSpan.Zero;
            }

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
