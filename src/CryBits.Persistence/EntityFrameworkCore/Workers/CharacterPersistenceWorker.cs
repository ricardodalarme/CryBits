using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;

namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// Writes character snapshots off the simulation thread, one in-flight save per character.
/// </summary>
/// <remarks>
/// <para>
/// The server enqueues an immutable <see cref="CharacterRecord"/> and never awaits the database. The
/// caller decides when a character is worth saving; the worker writes what it is given as soon as it can,
/// keeps only the newest snapshot of a character that waits, and writes disconnects and shutdowns first.
/// </para>
/// <para>
/// A save that loses an optimistic race is reloaded and merged on the safe fields only (last seen and
/// played time); the newer stored state is never overwritten by the stale snapshot. A second loss is
/// reported as <see cref="CharacterPersistenceDisposition.Failed"/>.
/// </para>
/// <para>
/// A failed write is never dropped: it is reported and retried with a growing delay, and the character
/// stays pending (<see cref="HasPending"/>) until it is stored, so nobody loads the older copy. Only a
/// character that no longer exists is given up.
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
public sealed class CharacterPersistenceWorker : IDisposable
{
    /// <summary>How many times a lost joint-save race reloads both versions before backing off.</summary>
    /// <remarks>
    /// A conflict that never clears must not reload both rows in a tight loop forever. After this many
    /// version refreshes the pair stays pending and keeps retrying with the longer poll interval, so no
    /// side is ever written alone and an operator sees the failures through the outcome observer and the
    /// server's stuck-pair log.
    /// </remarks>
    public const int MaxJointConflictRetries = 3;

    private readonly ICharacterPersistenceGateway _gateway;
    private readonly CharacterPersistenceWorkerOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Action<CharacterPersistenceOutcome>? _observer;
    private readonly SemaphoreSlim _signal = new(0);
    private readonly SemaphoreSlim _saveSlots;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, DueSnapshot> _due = [];
    private readonly Dictionary<Guid, CharacterSnapshotWorkItem> _deferred = [];
    private readonly Dictionary<Guid, Task> _inFlight = [];
    private readonly Dictionary<Guid, long> _savedVersions = [];
    private readonly HashSet<Guid> _evictWhenDrained = [];

    /// <summary>Consecutive failed writes per character, for the retry delay. Guarded by the gate.</summary>
    private readonly Dictionary<Guid, int> _retries = [];

    /// <summary>
    /// Characters whose last write failed without an answer about the version, so it may have committed.
    /// Guarded by the gate.
    /// </summary>
    private readonly HashSet<Guid> _unconfirmed = [];

    /// <summary>Unwritten joint saves, oldest first. Guarded by the gate.</summary>
    private readonly List<Group> _groups = [];
    private bool _closed;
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
        Action<CharacterPersistenceOutcome>? observer = null
    )
    {
        ArgumentNullException.ThrowIfNull(gateway);
        _gateway = gateway;
        _options = options ?? new CharacterPersistenceWorkerOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _observer = observer;

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.Capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.MaxConcurrentSaves);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.FlushTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.IdlePollInterval, TimeSpan.Zero);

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

    /// <summary>The character and joint saves whose last write failed and that are waiting to be retried.</summary>
    public int FailingCount
    {
        get
        {
            lock (_gate)
            {
                return _retries.Count + _groups.Count(static group => group.Attempts > 0);
            }
        }
    }

    /// <summary>The number of characters whose latest saved version is currently cached in memory.</summary>
    public int TrackedVersionCount
    {
        get
        {
            lock (_gate)
            {
                return _savedVersions.Count;
            }
        }
    }

    /// <summary>Whether a snapshot of the character is accepted and not yet stored.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <returns><see langword="true"/> while a write is waiting or running.</returns>
    public bool HasPending(Guid characterId)
    {
        lock (_gate)
        {
            return HasPendingLocked(characterId);
        }
    }

    /// <summary>
    /// Releases the cached version of a character that has left the world once its pending writes finish.
    /// </summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <remarks>
    /// When no write is pending, the cached version is removed immediately; otherwise it is removed as soon as
    /// the last pending write completes. A later login reloads the latest version from the database.
    /// </remarks>
    public void Forget(Guid characterId)
    {
        lock (_gate)
        {
            if (!HasPendingLocked(characterId))
            {
                _savedVersions.Remove(characterId);
                _evictWhenDrained.Remove(characterId);
            }
            else
            {
                _evictWhenDrained.Add(characterId);
            }
        }
    }

    private bool HasPendingLocked(Guid characterId) =>
        _due.ContainsKey(characterId)
        || _deferred.ContainsKey(characterId)
        || _inFlight.ContainsKey(characterId)
        || NewestGroupOf(characterId) is not null;

    /// <summary>Whether the joint save with this exact change identity has not been stored yet.</summary>
    /// <param name="changeId">The outbox message identity of the pair.</param>
    /// <returns><see langword="true"/> while that pair is still waiting or being written.</returns>
    public bool IsJointSavePending(Guid changeId)
    {
        lock (_gate)
        {
            return _groups.Exists(group => group.Change.Id == changeId);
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
    /// <remarks>
    /// Nothing accepted is ever dropped to make room. A routine snapshot of one more character than
    /// <see cref="CharacterPersistenceWorkerOptions.Capacity"/> is refused and the caller keeps it; a
    /// disconnect or shutdown snapshot is the last copy of someone leaving and is always accepted.
    /// </remarks>
    public bool TryEnqueue(CharacterSnapshotWorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        lock (_gate)
        {
            if (_closed)
            {
                return false;
            }

            if (item.Priority > CharacterSnapshotPriority.Disconnect)
            {
                _evictWhenDrained.Remove(item.CharacterId);
            }

            if (NewestGroupOf(item.CharacterId) is { IsWriting: false } group)
            {
                group.Members[item.CharacterId] = item.Snapshot;
            }
            else if (_inFlight.ContainsKey(item.CharacterId))
            {
                _deferred[item.CharacterId] = Newest(_deferred.GetValueOrDefault(item.CharacterId), item);
            }
            else if (_due.TryGetValue(item.CharacterId, out var waiting))
            {
                // A newer snapshot never moves the write later, or a character that keeps changing would
                // never be stored; a failed write keeps its retry delay unless the character is leaving.
                _due[item.CharacterId] = new DueSnapshot(
                    Newest(waiting.Item, item),
                    IsUrgent(item.Priority) ? _timeProvider.GetUtcNow() : waiting.DueAt
                );
            }
            else if (_due.Count < _options.Capacity || IsUrgent(item.Priority))
            {
                _due[item.CharacterId] = new DueSnapshot(item, _timeProvider.GetUtcNow());
            }
            else
            {
                return false;
            }
        }

        _signal.Release();
        return true;
    }

    /// <summary>Whether a number of joint trade saves would still fit the worker's capacity.</summary>
    /// <param name="count">The number of joint saves about to be staged.</param>
    /// <returns>
    /// <see langword="true"/> when the worker is still accepting snapshots and that many joint saves fit
    /// within the configured capacity.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    /// <remarks>
    /// The server uses this while a zone tick is still abortable so a batch of staged trades that cannot
    /// all fit is refused before any of them is handed to the worker.
    /// </remarks>
    public bool CanEnqueueTogether(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        if (count == 0)
        {
            return true;
        }

        lock (_gate)
        {
            return !_closed && _groups.Count + count <= _options.Capacity;
        }
    }

    /// <summary>Queues two characters that changed together, to be written in one transaction.</summary>
    /// <param name="first">The first character after the change.</param>
    /// <param name="second">The second character after the change.</param>
    /// <param name="change">The durable record of the change, written in the same transaction.</param>
    /// <returns><see langword="true"/> when the pair was accepted.</returns>
    /// <remarks>
    /// Older pending snapshots of both characters are dropped, and every later snapshot replaces the
    /// character inside the pair until it is written, so neither is ever stored without the other. A failed
    /// write is retried and never split.
    /// </remarks>
    public bool TryEnqueueTogether(CharacterRecord first, CharacterRecord second, OutboxMessage change)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(change);

        lock (_gate)
        {
            if (_closed || _groups.Count >= _options.Capacity || first.Id == second.Id)
            {
                return false;
            }

            AddGroup(change, [first, second]);
        }

        _signal.Release();
        return true;
    }

    /// <summary>
    /// Writes one character together with what its change carries, such as the bank it moved items with.
    /// </summary>
    /// <returns><see langword="false"/> when the worker is closed or full.</returns>
    public bool TryEnqueueWith(CharacterRecord record, OutboxMessage change)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(change);

        lock (_gate)
        {
            if (_closed || _groups.Count >= _options.Capacity)
            {
                return false;
            }

            AddGroup(change, [record]);
        }

        _signal.Release();
        return true;
    }

    private void AddGroup(OutboxMessage change, ReadOnlySpan<CharacterRecord> records)
    {
        var group = new Group(change, _timeProvider.GetUtcNow());
        foreach (var record in records)
        {
            _due.Remove(record.Id);
            _deferred.Remove(record.Id);
            _retries.Remove(record.Id);
            _evictWhenDrained.Remove(record.Id);
            group.Members[record.Id] = record;
        }

        _groups.Add(group);
    }

    /// <summary>Runs the worker until the token is cancelled, or it was flushed and everything is stored.</summary>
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
                if (IsClosed() && PendingCount() == 0)
                {
                    return;
                }

                try
                {
                    await _signal.WaitAsync(NextWait(), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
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
        CancellationToken cancellationToken = default
    )
    {
        lock (_gate)
        {
            _closed = true;
        }

        _signal.Release();
        var limit = timeout ?? _options.FlushTimeout;
        var deadline = _timeProvider.GetUtcNow() + limit;

        MakeEverythingDue();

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

    private void MakeEverythingDue()
    {
        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            foreach (var characterId in _due.Keys.ToArray())
            {
                _due[characterId] = new DueSnapshot(_due[characterId].Item, now);
            }

            foreach (var group in _groups)
            {
                group.DueAt = now;
            }
        }
    }

    private void Pump()
    {
        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            PumpGroups(now);
            List<CharacterSnapshotWorkItem>? ready = null;
            // Someone leaving is written before routine saves when the save slots are full.
            foreach (var (characterId, due) in _due.OrderBy(static pair => pair.Value.Item.Priority))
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
                _inFlight[item.CharacterId] = Task.Run(() => SaveAsync(item), CancellationToken.None);
            }
        }
    }

    private void PumpGroups(DateTimeOffset now)
    {
        // A group waits for every older group that shares a character or a bank, so changes land in order.
        HashSet<Guid> earlier = [];
        HashSet<(string, Guid)> earlierBanks = [];
        foreach (var group in _groups)
        {
            var blocked =
                group.IsWriting
                || group.DueAt > now
                || group.Members.Keys.Any(id => earlier.Contains(id) || _inFlight.ContainsKey(id))
                || group.Change.Banks.Any(bank => earlierBanks.Contains((bank.Owner, bank.BankId)));
            earlier.UnionWith(group.Members.Keys);
            earlierBanks.UnionWith(group.Change.Banks.Select(static bank => (bank.Owner, bank.BankId)));
            if (blocked || !_saveSlots.Wait(0))
            {
                continue;
            }

            group.IsWriting = true;
            var write = Task.Run(() => SaveGroupAsync(group), CancellationToken.None);
            foreach (var characterId in group.Members.Keys)
            {
                _inFlight[characterId] = write;
            }
        }
    }

    private async Task SaveGroupAsync(Group group)
    {
        ImmutableArray<CharacterRecord> records;
        lock (_gate)
        {
            records =
            [
                .. group.Members.Values.Select(record =>
                    _savedVersions.TryGetValue(record.Id, out var version) && version > record.Version
                        ? record with
                        {
                            Version = version,
                        }
                        : record
                ),
            ];
        }

        var result = Result<ImmutableArray<CharacterRecord>>.Fail(
            PersistenceErrors.UnavailableError("The joint save did not finish.")
        );
        Dictionary<Guid, Result<CharacterRecord>> reloaded = [];
        try
        {
            result = await _gateway
                .SaveTogetherAsync(records, [group.Change], CancellationToken.None)
                .ConfigureAwait(false);

            // A lost acknowledgement or a deleted character would otherwise fail the same way forever.
            // A conflict refreshes both versions a bounded number of times; past that the pair keeps
            // retrying with a slower poll instead of reloading both rows on every attempt.
            if (
                result.IsFailure
                && (
                    result.Error.Code == PersistenceErrors.NotFound
                    || (
                        result.Error.Code == PersistenceErrors.Conflict
                        && group.ConflictRetries < MaxJointConflictRetries
                    )
                )
            )
            {
                foreach (var record in records)
                {
                    reloaded[record.Id] = await _gateway
                        .LoadAsync(record.Id, CancellationToken.None)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception)
        {
            result = Result<ImmutableArray<CharacterRecord>>.Fail(
                PersistenceErrors.UnavailableError($"Writing a joint save failed: {exception.Message}")
            );
        }
        finally
        {
            CompleteGroup(group, result, reloaded);
        }

        foreach (var record in records)
        {
            _observer?.Invoke(
                new CharacterPersistenceOutcome(
                    record.Id,
                    result.IsSuccess ? CharacterPersistenceDisposition.Saved : CharacterPersistenceDisposition.Failed,
                    result.IsSuccess ? null : result.Error
                )
            );
        }
    }

    private void CompleteGroup(
        Group group,
        Result<ImmutableArray<CharacterRecord>> result,
        Dictionary<Guid, Result<CharacterRecord>> reloaded
    )
    {
        lock (_gate)
        {
            group.IsWriting = false;
            foreach (var characterId in group.Members.Keys.ToArray())
            {
                _inFlight.Remove(characterId);
                var hasNewer = _deferred.Remove(characterId, out var newer);
                if (result.IsSuccess)
                {
                    if (hasNewer)
                    {
                        _due[characterId] = new DueSnapshot(newer!, _timeProvider.GetUtcNow());
                    }
                }
                else if (hasNewer)
                {
                    // Writing it alone would store one side of the change.
                    (NewestGroupOf(characterId) ?? group).Members[characterId] = newer!.Snapshot;
                }
            }

            if (result.IsSuccess)
            {
                _groups.Remove(group);
                foreach (var stored in result.Value)
                {
                    _savedVersions[stored.Id] = stored.Version;
                    if (!HasPendingLocked(stored.Id) && (_evictWhenDrained.Remove(stored.Id) || _closed))
                    {
                        _savedVersions.Remove(stored.Id);
                    }
                }

                _saved += result.Value.Length;
            }
            else
            {
                foreach (var (characterId, loaded) in reloaded)
                {
                    if (loaded.IsSuccess)
                    {
                        var version = loaded.Value.Version;
                        _savedVersions[characterId] = version;
                        group.Members[characterId] = group.Members[characterId] with { Version = version };
                    }
                    else if (loaded.Error.Code == PersistenceErrors.NotFound)
                    {
                        // Nothing left to store for it; the other side must still be saved.
                        group.Members.Remove(characterId);
                        _savedVersions.Remove(characterId);
                        _evictWhenDrained.Remove(characterId);
                    }
                }

                if (group.Members.Count == 0)
                {
                    _groups.Remove(group);
                }

                group.Attempts++;
                if (result.Error.Code == PersistenceErrors.Conflict)
                {
                    group.ConflictRetries++;
                }

                // A flush has no time to back off; otherwise a conflict that exhausted its version
                // refreshes drops to a long poll so it cannot spin on the same stale pair.
                var polls =
                    _closed ? 1
                    : group.ConflictRetries > MaxJointConflictRetries ? 100
                    : Math.Min(1 << Math.Min(group.Attempts, 7), 100);
                group.DueAt = _timeProvider.GetUtcNow() + (_options.IdlePollInterval * polls);
                _failed++;
            }
        }

        _saveSlots.Release();
    }

    private Group? NewestGroupOf(Guid characterId) => _groups.FindLast(group => group.Members.ContainsKey(characterId));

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
                var snapshot =
                    item.Snapshot.Version == expectedVersion
                        ? item.Snapshot
                        : item.Snapshot with
                        {
                            Version = expectedVersion,
                        };

                var result = await _gateway
                    .SaveAsync(snapshot, expectedVersion, CancellationToken.None)
                    .ConfigureAwait(false);

                // A write that committed before its answer was lost moved the version; merging would keep
                // that older state over this newer one.
                if (
                    result.IsFailure
                    && result.Error.Code == PersistenceErrors.Conflict
                    && IsUnconfirmed(item.CharacterId)
                )
                {
                    var loaded = await _gateway
                        .LoadAsync(item.CharacterId, CancellationToken.None)
                        .ConfigureAwait(false);
                    if (loaded.IsSuccess)
                    {
                        result = await _gateway
                            .SaveAsync(
                                snapshot with
                                {
                                    Version = loaded.Value.Version,
                                },
                                loaded.Value.Version,
                                CancellationToken.None
                            )
                            .ConfigureAwait(false);
                    }
                }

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
            catch (Exception exception)
            {
                error = PersistenceErrors.UnavailableError(
                    $"Writing character {item.CharacterId} failed: {exception.Message}"
                );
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

                var hasNewer = _deferred.Remove(item.CharacterId, out var newer);
                if (disposition == CharacterPersistenceDisposition.Failed)
                {
                    _failed++;
                    ScheduleRetry(hasNewer ? newer! : item, error);
                }
                else
                {
                    _saved++;
                    _retries.Remove(item.CharacterId);
                    _unconfirmed.Remove(item.CharacterId);
                    if (hasNewer)
                    {
                        _due[item.CharacterId] = new DueSnapshot(newer!, _timeProvider.GetUtcNow());
                    }
                    else if (
                        !HasPendingLocked(item.CharacterId)
                        && (
                            _evictWhenDrained.Remove(item.CharacterId)
                            || item.Priority == CharacterSnapshotPriority.Shutdown
                            || _closed
                        )
                    )
                    {
                        _savedVersions.Remove(item.CharacterId);
                    }
                }
            }

            _saveSlots.Release();
        }

        _observer?.Invoke(new CharacterPersistenceOutcome(item.CharacterId, disposition, error));
    }

    private bool IsUnconfirmed(Guid characterId)
    {
        lock (_gate)
        {
            return _unconfirmed.Contains(characterId);
        }
    }

    /// <summary>Keeps a failed snapshot pending. The caller holds the gate.</summary>
    private void ScheduleRetry(CharacterSnapshotWorkItem item, Error? error)
    {
        var characterId = item.CharacterId;

        // A deleted character has nothing to store, and a joint save that holds it supersedes this one.
        if (error?.Code == PersistenceErrors.NotFound)
        {
            _retries.Remove(characterId);
            _unconfirmed.Remove(characterId);
            _savedVersions.Remove(characterId);
            _evictWhenDrained.Remove(characterId);
            return;
        }

        if (NewestGroupOf(characterId) is not null)
        {
            _retries.Remove(characterId);
            _unconfirmed.Remove(characterId);
            return;
        }

        if (error?.Code != PersistenceErrors.Conflict)
        {
            _unconfirmed.Add(characterId);
        }

        var attempt = _retries.GetValueOrDefault(characterId);
        _retries[characterId] = attempt + 1;

        // Doubles up to a hundred polls (ten seconds by default); a shutdown flush has no time to wait.
        var polls = _closed ? 1 : Math.Min(1 << Math.Min(attempt, 7), 100);
        _due[characterId] = new DueSnapshot(item, _timeProvider.GetUtcNow() + (_options.IdlePollInterval * polls));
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
            return _savedVersions.TryGetValue(item.CharacterId, out var version) && version > item.Snapshot.Version
                ? version
                : item.Snapshot.Version;
        }
    }

    private async Task<Result<CharacterRecord>> MergeAsync(CharacterSnapshotWorkItem item)
    {
        var loaded = await _gateway.LoadAsync(item.CharacterId, CancellationToken.None).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        var current = loaded.Value;
        var pending = item.Snapshot;

        var playedTicks = Math.Max(current.State.PlayedTicks, pending.State.PlayedTicks);
        var lastSeenAt = Latest(current.LastSeenAt, pending.LastSeenAt, pending.State.LastSeenAt);
        var updatedAt = pending.UpdatedAt > current.UpdatedAt ? pending.UpdatedAt : current.UpdatedAt;

        var state = current.State with { PlayedTicks = playedTicks };
        if (lastSeenAt is not null)
        {
            state = state with { LastSeenAt = lastSeenAt.Value };
        }

        var merged = current.WithState(state, current.ContentRevision, updatedAt, lastSeenAt);
        return await _gateway.SaveAsync(merged, current.Version, CancellationToken.None).ConfigureAwait(false);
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
            return _due.Count + _deferred.Count + _inFlight.Count + _groups.Count;
        }
    }

    private CharacterPersistenceFlushResult Snapshot(bool timedOut, int pending)
    {
        lock (_gate)
        {
            return new CharacterPersistenceFlushResult(_saved, _failed, pending, timedOut);
        }
    }

    private bool IsClosed()
    {
        lock (_gate)
        {
            return _closed;
        }
    }

    private static bool IsUrgent(CharacterSnapshotPriority priority) =>
        priority <= CharacterSnapshotPriority.Disconnect;

    /// <summary>The newer record, with the higher urgency of the two.</summary>
    private static CharacterSnapshotWorkItem Newest(
        CharacterSnapshotWorkItem? waiting,
        CharacterSnapshotWorkItem incoming
    ) =>
        waiting is null || incoming.Priority <= waiting.Priority
            ? incoming
            : new CharacterSnapshotWorkItem(incoming.CharacterId, incoming.Snapshot, waiting.Priority);

    private static DateTimeOffset? Latest(params ReadOnlySpan<DateTimeOffset?> values)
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

    /// <inheritdoc />
    public void Dispose()
    {
        _signal.Dispose();
        _saveSlots.Dispose();
    }

    private readonly record struct DueSnapshot(CharacterSnapshotWorkItem Item, DateTimeOffset DueAt);

    private sealed class Group(OutboxMessage change, DateTimeOffset dueAt)
    {
        public OutboxMessage Change { get; } = change;

        public Dictionary<Guid, CharacterRecord> Members { get; } = [];

        public DateTimeOffset DueAt { get; set; } = dueAt;

        public bool IsWriting { get; set; }

        public int Attempts { get; set; }

        public int ConflictRetries { get; set; }
    }
}
