using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Contracts.Components;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.GroundItems;
using CryBits.Server.Observability;
using CryBits.Server.Ticking;
using CryBits.Simulation.Snapshots;
using Microsoft.Extensions.Logging;
using SimulationSnapshot = CryBits.Simulation.Snapshots.CharacterSnapshot;

namespace CryBits.Server.Persistence;

/// <summary>
/// Tuning for the tick-side character persistence boundary.
/// </summary>
/// <remarks>
/// The debounce window is expressed in seconds for configuration and resolved to authoritative ticks once,
/// from the tick rate, so the queue itself never reads a clock. The five-second default is one hundred and
/// fifty ticks at thirty hertz.
/// </remarks>
public sealed record TickPersistenceOptions
{
    /// <summary>The default maximum number of characters with a pending snapshot.</summary>
    public const int DefaultCapacity = 512;

    /// <summary>The default debounce window, in seconds.</summary>
    public const int DefaultDebounceSeconds = 5;

    /// <summary>The default age, in ticks, after which an unstored pair is logged as stuck.</summary>
    public const int DefaultStuckTradeTicks = 15 * 30;

    /// <summary>The maximum number of characters with a pending snapshot.</summary>
    public int Capacity { get; init; } = DefaultCapacity;

    /// <summary>How long a dirty snapshot is coalesced, in seconds.</summary>
    public int DebounceSeconds { get; init; } = DefaultDebounceSeconds;

    /// <summary>How many authoritative ticks a joint save may stay unstored before it is logged as stuck.</summary>
    public int StuckTradeTicks { get; init; } = DefaultStuckTradeTicks;

    /// <summary>Resolves the debounce window to ticks at the supplied rate.</summary>
    /// <param name="rate">The fixed tick rate.</param>
    /// <returns>The number of ticks a dirty snapshot waits, at least one.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rate"/> is not initialized.</exception>
    public int ResolveDebounceTicks(TickRate rate)
    {
        if (rate.Hertz < TickRate.MinHertz)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rate),
                rate,
                "The tick rate is not initialized; construct it with a positive hertz value.");
        }

        var seconds = Math.Max(DebounceSeconds, 1);
        return Math.Max(rate.Hertz * seconds, 1);
    }
}

/// <summary>
/// The tick boundary of character durability.
/// </summary>
/// <remarks>
/// <para>
/// The simulation's persistence phase calls <see cref="TryEnqueue"/> with an immutable character snapshot.
/// This type projects it onto the durable record the session loaded, debounces it in ticks, and hands it to
/// <see cref="ICharacterPersistenceWorker"/> when it is due. It never opens a database, never awaits, and
/// never throws into the tick.
/// </para>
/// <para>
/// The durable identity is bound explicitly, before the character can be simulated:
/// <see cref="BindCharacter"/> records the entity key a spawn produced and the record it was loaded from. An
/// unbound key is refused rather than guessed, because a snapshot carries no account, version, or durable
/// identity and inventing them would write a row the loader never read.
/// </para>
/// <para>
/// Priority is the shutdown/disconnect-over-dirty-over-periodic order. A disconnect or shutdown snapshot is
/// handed over immediately; a dirty snapshot waits for the debounce window so a burst of ticks becomes one
/// write. One pending snapshot per character is kept, and the worker keeps one save in flight per
/// character, so a busy character can never queue a write per tick.
/// </para>
/// <para>
/// A refused enqueue is retried on the next tick instead of being dropped, and a flush that does not
/// complete marks the boundary degraded. The host reads <see cref="IsDegraded"/> (or its runtime status) to
/// report the server unhealthy; a failed flush is never silently ignored.
/// </para>
/// <para>
/// <b>Drain.</b> The session snapshot a drain carries is the state the character had when it was selected,
/// so a disconnect must not write it over a fresher save. The boundary remembers the record of the last
/// successful projection per entity key and the drain overload prefers it; only a character that never
/// projected falls back to the session record. The remembered record outlives the binding, because the tick
/// releases a disconnecting observer before the session drain enqueues its save, and the successful drain
/// save consumes it.
/// </para>
/// <para>
/// <b>Quiescence:</b> the boundary is driven by the tick thread. The host stops the tick driver (or the
/// pipeline) before it calls <see cref="FlushAsync"/>; flushing while a tick is in progress is a host
/// programming error. The boundary enforces the contract instead of trusting it: a flush seals the boundary,
/// so a later <see cref="BeginTick"/>, <see cref="Pump"/>, <see cref="TryEnqueue"/>, or
/// <see cref="RequestSave(CryBits.Persistence.Models.CharacterRecord, CharacterSavePriority)"/> is ignored
/// rather than mutating a queue the flush already drained, and the
/// flush uses its own scratch buffer so it can never overwrite the tick's due batch.
/// </para>
/// <para>
/// <b>Replication visibility:</b> a pair save is withheld from the trade fact until the worker stores it,
/// but the simulated inventories (trades and pickups) are replicated on the commit tick. A client can
/// therefore see the moved stacks one tick before the pair transaction is durable; accepting that short
/// window keeps replication on the tick boundary instead of projecting pre-change state backwards, and a
/// stop before storage reloads the pre-change durable rows with every item conserved.
/// </para>
/// <para>
/// <b>Ground-item custody:</b> a dropped stack is held in the owner's durable record until pickup or
/// destruction. Loading that record while the ground stack is live removes the live escrow once through
/// <see cref="ILiveItemCustodyLoad"/> before the spawn request and session snapshot are built, so a
/// reconnect cannot duplicate it; a full inventory refuses the durable write instead of omitting the active
/// escrow, and a discarded or restarted zone returns and releases its escrows.
/// </para>
/// <para>
/// <b>Threading</b> (ADR-055 shutdown order, W7-H review W-1): the tick thread owns projection, but a
/// session drain runs on its own thread and both reads and consumes the projection and played-time tables.
/// Every access to those tables, and to the binding table they hang off, takes one gate; the gate is never
/// held across a worker handover, an await, or a queue operation, so a slow store cannot block the tick and
/// the drain can never observe a half-updated table. The queue itself is independently synchronized, so a
/// drain enqueue may interleave with a tick pump.
/// </para>
/// </remarks>
public sealed class TickCharacterPersistence : ICharacterSnapshotSink, ICharacterSnapshotRefusalSource, IPersistenceTickStep, ITradeJournal, IItemCustodyJournal, IPersistenceZoneStaging, ILiveItemCustodyLoad
{
    private readonly ICharacterPersistenceWorker _worker;
    private readonly CharacterSaveQueue _queue;
    private readonly TimeProvider _timeProvider;
    private readonly PersistenceMetrics? _metrics;
    private readonly ILogger<TickCharacterPersistence> _logger;

    /// <summary>
    /// Guards the binding, played-time, and projection tables.
    /// </summary>
    /// <remarks>
    /// The tick thread writes all three, but the session drain reads and consumes them on its own thread, so
    /// leaving them unguarded is a data race on a plain <see cref="Dictionary{TKey,TValue}"/> — a torn resize
    /// throws inside the drain or the tick. One gate covers every access. It is never held across a worker
    /// handover, an await, or a queue operation, so a slow store can never block the tick behind a drain.
    /// </remarks>
    private readonly Lock _stateGate = new();

    /// <summary>Held while due saves move to the worker, so none is ever in neither place.</summary>
    private readonly Lock _handoverGate = new();

    private readonly Dictionary<EntityKey, CharacterRecord> _bindings = [];
    private readonly Dictionary<Guid, EntityKey> _keysByCharacter = [];

    /// <summary>
    /// The last durable record a successful projection produced, per bound entity key.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the only fresher-than-selection state the boundary can vouch for. A drain does not run the
    /// simulation's persistence phase, so a disconnect save that wrote the session's selection-time record
    /// would overwrite a newer row with the state the character had when it was loaded.
    /// </para>
    /// <para>
    /// The entry is written when a projection succeeds — even if the queue then refused the save, because
    /// the projection is still the freshest simulated state. It outlives the binding on purpose: the tick may
    /// release a disconnecting session's observer, and unbind its character, before the session drain
    /// enqueues the save, and the drain still has to write the freshest state. A successful drain save
    /// consumes the entry, a rebind of the same character discards it, and a character that never projected
    /// has no entry, so the drain falls back to the session snapshot.
    /// </para>
    /// </remarks>
    private readonly Dictionary<EntityKey, CharacterRecord> _projected = [];
    private readonly List<EntityKey> _projectedScratch = [];

    /// <summary>
    /// The authoritative played-time accumulator of each bound character.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the source of played time. A character's played ticks advance by the authoritative ticks it
    /// was bound to the world between two saves; downtime, a reload, and a character that is not loaded
    /// therefore add nothing. A wall clock is never read, so the value stays deterministic against a replay.
    /// </para>
    /// <para>
    /// The entry keeps the running total at the last accepted save, not just the tick of that save: adding
    /// only the newest interval onto the initial loaded record would drop every earlier interval. The
    /// entry survives an unbind until the session drain consumes it, because the tick releases the binding
    /// before the drain enqueues the final save; a rebind starts a fresh clock from the loaded record.
    /// </para>
    /// </remarks>
    private readonly Dictionary<EntityKey, PlayedClock> _played = [];
    private readonly CharacterSaveRequest[] _due;
    private readonly CharacterSaveRequest[] _flushBuffer;
    private readonly List<StagedSnapshot> _stagedSnapshots = [];
    private readonly List<StagedTrade> _stagedTrades = [];
    private readonly Dictionary<TradeId, PendingTrade> _pendingTrades = [];
    private readonly List<TradeId> _pendingTradeScratch = [];
    private readonly Dictionary<EntityKey, GroundEscrow> _escrows = [];
    private readonly List<GroundEscrow> _escrowScratch = [];
    private readonly List<StagedCustody> _stagedCustody = [];
    private readonly Dictionary<EntityKey, long> _projectedTicks = [];
    private const ulong TradeChangeDomain = 0x74726164652E636DUL;
    private const ulong ItemCustodyChangeDomain = 0x6974656D2E706963UL;
    private readonly int _stuckTradeTicks;

    /// <summary>
    /// Deferred snapshot refusals, grouped by the zone whose commit refused them. Tick-thread only.
    /// </summary>
    /// <remarks>
    /// A snapshot refusal is reported only to the zone that produced the snapshot, so one zone's snapshot
    /// system can never drain or apply another zone's refusal. Both the commit and the snapshot system run
    /// on the authoritative tick thread, so no gate is needed.
    /// </remarks>
    private readonly Dictionary<ZoneId, Queue<StagedSnapshotRefusal>> _refusedSnapshots = [];

    private Tick _tick;
    private int _tickStarted;
    private int _sealed;
    private int _degraded;
    private ZoneId _stagingZone = ZoneId.Empty;

    /// <summary>Creates the boundary.</summary>
    /// <param name="worker">The debounced persistence worker.</param>
    /// <param name="rate">The fixed tick rate, used to resolve the debounce window.</param>
    /// <param name="options">The tuning, or <see langword="null"/> for the defaults.</param>
    /// <param name="timeProvider">The clock used for write timestamps, or <see langword="null"/> for the system clock.</param>
    /// <param name="metrics">The metrics recorder, or <see langword="null"/> when none is configured.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <exception cref="ArgumentNullException"><paramref name="worker"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate or the options are out of range.</exception>
    public TickCharacterPersistence(
        ICharacterPersistenceWorker worker,
        TickRate rate,
        TickPersistenceOptions? options = null,
        TimeProvider? timeProvider = null,
        PersistenceMetrics? metrics = null,
        ILogger<TickCharacterPersistence>? logger = null)
    {
        _worker = worker ?? throw new ArgumentNullException(nameof(worker));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _metrics = metrics;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<TickCharacterPersistence>.Instance;

        var resolved = options ?? new TickPersistenceOptions();
        _queue = new CharacterSaveQueue(resolved.Capacity, resolved.ResolveDebounceTicks(rate));
        _due = new CharacterSaveRequest[resolved.Capacity];
        _flushBuffer = new CharacterSaveRequest[resolved.Capacity];
        _stuckTradeTicks = Math.Max(resolved.StuckTradeTicks, 1);
    }

    /// <summary>The pending-save queue.</summary>
    public CharacterSaveQueue Queue => _queue;

    /// <summary>The number of characters whose identity is bound to a durable record.</summary>
    /// <remarks>Read under the state gate: a drain may unbind a character on another thread.</remarks>
    public int BoundCharacterCount
    {
        get
        {
            lock (_stateGate)
            {
                return _bindings.Count;
            }
        }
    }

    /// <inheritdoc />
    public bool IsDegraded => Volatile.Read(ref _degraded) != 0;

    /// <summary>Binds a spawned character entity to the durable record its session loaded.</summary>
    /// <param name="key">The stable entity key the spawn produced.</param>
    /// <param name="record">The loaded record.</param>
    /// <exception cref="ArgumentException"><paramref name="key"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>
    /// The binding is keyed by both the entity key the simulation uses and the durable character identity,
    /// so rebinding the same character under a new key (a reconnect after a zone handoff or a respawn on a
    /// fresh entity) replaces the old binding instead of leaking it. The identity is authoritative: a
    /// character has at most one binding at a time.
    /// </para>
    /// <para>
    /// The key must stay stable for the whole life of the spawned entity and is released through
    /// <see cref="UnbindCharacter(EntityKey)"/> on despawn or zone leave; a host that never unbinds keeps
    /// one small record per character that ever played, which is a leak, not a save.
    /// </para>
    /// </remarks>
    public void BindCharacter(EntityKey key, CharacterRecord record)
    {
        _ = EnsureCharacterBound(key, record);
    }

    /// <summary>Binds a character unless the same entity key is already bound to the same durable version.</summary>
    /// <param name="key">The stable entity key the spawn produced.</param>
    /// <param name="record">The loaded record.</param>
    /// <returns>
    /// <see langword="true"/> when a binding was created or replaced; <see langword="false"/> when the same
    /// entity key was already bound to the same durable record version and nothing changed.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="key"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The spawn step binds the character once and replication registration calls this again when the
    /// first observer is created. The second call must not reset the played-time origin or discard the
    /// projection the tick already produced, so an already-bound identical version is a no-op.
    /// </remarks>
    public bool EnsureCharacterBound(EntityKey key, CharacterRecord record)
    {
        if (key.IsEmpty)
        {
            throw new ArgumentException("A character binding must name a real entity key.", nameof(key));
        }

        ArgumentNullException.ThrowIfNull(record);

        lock (_stateGate)
        {
            if (_bindings.TryGetValue(key, out var existing)
                && existing.Id == record.Id
                && existing.Version == record.Version)
            {
                _keysByCharacter[record.Id] = key;
                return false;
            }

            if (_keysByCharacter.TryGetValue(record.Id, out var previousKey) && previousKey != key)
            {
                _bindings.Remove(previousKey);
                _played.Remove(previousKey);
            }

            // A rebind starts a new binding of the same character: any projection the previous binding
            // produced is stale for the new entity, and the character has at most one binding at a time.
            DiscardProjectionLocked(record.Id);

            _bindings[key] = record;
            _keysByCharacter[record.Id] = key;
            _played[key] = new PlayedClock(record.State.PlayedTicks, _tick.Value);
            return true;
        }
    }

    /// <inheritdoc />
    public CharacterRecord ExcludeLiveEscrow(CharacterRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        lock (_stateGate)
        {
            return RemoveEscrowFromLoadedLocked(record);
        }
    }

    /// <summary>Releases the binding of a character that left the world.</summary>
    /// <param name="key">The entity key the session bound.</param>
    /// <returns><see langword="true"/> when a binding was released.</returns>
    /// <remarks>
    /// The last projected record is kept: a disconnect releases the observer on the tick before the session
    /// drain enqueues its save, and the drain must still write the freshest state. The drain save consumes it.
    /// </remarks>
    public bool UnbindCharacter(EntityKey key)
    {
        lock (_stateGate)
        {
            if (!_bindings.Remove(key, out var record))
            {
                return false;
            }

            if (_keysByCharacter.TryGetValue(record.Id, out var boundKey) && boundKey == key)
            {
                _keysByCharacter.Remove(record.Id);
            }

            return true;
        }
    }

    /// <summary>Releases the binding of a character by its durable identity.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <returns><see langword="true"/> when a binding was released.</returns>
    public bool UnbindCharacter(Guid characterId)
    {
        lock (_stateGate)
        {
            if (!_keysByCharacter.Remove(characterId, out var key))
            {
                return false;
            }

            _bindings.Remove(key);
            return true;
        }
    }

    /// <summary>Whether a character is still in the world or has a save that is not stored yet.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <returns><see langword="true"/> while loading it could read an older copy.</returns>
    public bool HasPendingSave(Guid characterId)
    {
        lock (_handoverGate)
        {
            lock (_stateGate)
            {
                if (_keysByCharacter.ContainsKey(characterId)
                    || HasPendingTradeLocked(characterId))
                {
                    return true;
                }
            }

            return _queue.Contains(characterId) || _worker.HasPending(characterId);
        }
    }

    /// <summary>Queues a session's character from the drain path, with its played time applied.</summary>
    /// <param name="snapshot">The runtime snapshot the session loaded and last projected.</param>
    /// <param name="priority">The urgency; a disconnect or a shutdown bypasses the debounce window.</param>
    /// <returns><see langword="true"/> when the snapshot is queued.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>
    /// The drain path does not pass through the simulation's persistence phase, so it calls this overload
    /// instead of <see cref="RequestSave(CharacterRecord, CharacterSavePriority)"/>.
    /// </para>
    /// <para>
    /// <b>Which record is written.</b> The last record a successful projection produced is preferred: the
    /// session snapshot carries the state the character had when it was <i>selected</i>, and writing that on
    /// disconnect would silently roll the row back over a fresher save. The snapshot's own record is used
    /// only when nothing was ever projected — a session that never reached the simulation's persistence
    /// phase and has no fresher state to lose.
    /// </para>
    /// <para>
    /// The played time accrued since the last save is added here, from the same authoritative-tick source the
    /// tick path uses.
    /// </para>
    /// <para>
    /// An unbound snapshot is still queued with its own record. A session that never reached replication has
    /// no binding, and refusing the save would lose the character it selected.
    /// </para>
    /// </remarks>
    public bool RequestSave(Characters.CharacterSnapshot snapshot, CharacterSavePriority priority)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // Held across the queue handover (the queue never takes the gate back), so a trade cannot land
        // between reading the record and queuing it.
        lock (_stateGate)
        {
            CharacterRecord raw;

            lock (_stateGate)
            {
                raw = _projected.TryGetValue(snapshot.Key, out var projected)
                    ? projected
                    : snapshot.Record;

                if (_played.TryGetValue(snapshot.Key, out var clock))
                {
                    var elapsed = _tick.Value - clock.SavedAtTick;
                    var total = elapsed > 0 ? clock.TotalTicks + elapsed : clock.TotalTicks;
                    raw = WithPlayedTicks(raw, total);
                }
            }

            // The record is the un-overlaid raw state: either the freshest projection or the load-time record
            // the session's snapshot carried, which was already adjusted for live escrow. The active custody
            // is written back exactly once here.
            if (!TryOverlayEscrowLocked(snapshot.Key, raw, out var record))
            {
                _metrics?.Rejected();
                return false;
            }

            // The queue is entered outside the gate: it is independently synchronized, and a refused enqueue must
            // not hold the tick thread behind a draining session.
            if (!RequestSave(record, priority))
            {
                // The projection is retained, not consumed: the queue refused the save, and a retry still has to
                // write the freshest simulated state instead of the session's selection-time record.
                return false;
            }

            lock (_stateGate)
            {
                // The drain save consumed the projection: a second save must not resurrect state that was already
                // written, and the entry must not outlive the character's world lifetime once it is persisted.
                _projected.Remove(snapshot.Key);
                _projectedTicks.Remove(snapshot.Key);
                UpdateEscrowOwnerRecordLocked(snapshot.Key, raw);

                if (_bindings.ContainsKey(snapshot.Key))
                {
                    _played[snapshot.Key] = new PlayedClock(raw.State.PlayedTicks, _tick.Value);
                }
                else
                {
                    // The drain is the last save of an unbound character; nothing needs the clock afterwards.
                    _played.Remove(snapshot.Key);
                }
            }

            return true;
        }
    }

    /// <inheritdoc />
    public void BeginTick(Tick tick)
    {
        if (Volatile.Read(ref _sealed) != 0)
        {
            return;
        }

        lock (_stateGate)
        {
            if (Volatile.Read(ref _tickStarted) != 0 && tick.Value < _tick.Value)
            {
                throw new InvalidOperationException(
                    $"The persistence boundary is at tick {_tick.Value} and cannot begin tick {tick.Value}; authoritative ticks never move backwards.");
            }

            // Written under the gate because a drain reads it to resolve played time on its own thread.
            _tick = tick;
        }

        Volatile.Write(ref _tickStarted, 1);
    }

    /// <summary>Queues a disconnect-priority save for a record that is leaving the world.</summary>
    /// <param name="record">The record to write.</param>
    /// <param name="priority">The urgency; a disconnect and a shutdown bypass the debounce window.</param>
    /// <returns><see langword="true"/> when the snapshot is queued.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    public bool RequestSave(CharacterRecord record, CharacterSavePriority priority)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (Volatile.Read(ref _sealed) != 0)
        {
            _logger.LogWarning(
                "The character persistence boundary is sealed; the {Priority} save of character {CharacterId} was refused.",
                priority,
                record.Id);
            return false;
        }

        if (_queue.TryEnqueue(record, priority, CurrentTick()))
        {
            return true;
        }

        _metrics?.Rejected();
        _logger.LogWarning(
            "The character persistence queue refused the {Priority} save of character {CharacterId}.",
            priority,
            record.Id);

        return false;
    }

    /// <inheritdoc />
    public bool TryEnqueue(in SimulationSnapshot snapshot)
    {
        if (Volatile.Read(ref _sealed) != 0)
        {
            return false;
        }

        if (!TryProjectSnapshot(in snapshot, out var record, out var tick))
        {
            return false;
        }

        if (!_stagingZone.IsEmpty)
        {
            if (!snapshot.Zone.Equals(_stagingZone))
            {
                _metrics?.Rejected();
                _logger.LogError(
                    "A character snapshot for zone {SnapshotZone} was offered while zone {StagingZone} had an open effect scope; the snapshot was refused instead of staged for another zone.",
                    snapshot.Zone,
                    _stagingZone);
                return false;
            }

            _stagedSnapshots.Add(new StagedSnapshot(snapshot.Key, snapshot.Handle, snapshot.Zone, tick, record));
            return true;
        }

        return CommitSnapshot(snapshot.Key, tick, record);
    }

    /// <summary>Validates a snapshot and projects it onto the bound durable record.</summary>
    private bool TryProjectSnapshot(
        in SimulationSnapshot snapshot,
        out CharacterRecord record,
        out Tick tick)
    {
        CharacterRecord? baseline;
        long playedTicks = 0;

        lock (_stateGate)
        {
            baseline = _bindings.TryGetValue(snapshot.Key, out var bound) ? bound : null;

            if (baseline is not null)
            {
                // Played time advances by the authoritative ticks the character was bound for, never by a wall
                // clock: a replay of the same tick range must produce the same total. The accumulator already
                // carries every earlier interval, so only the interval since the last accepted save is added.
                playedTicks = _played.TryGetValue(snapshot.Key, out var clock)
                    ? clock.TotalTicks + Math.Max(0, snapshot.Tick.Value - clock.SavedAtTick)
                    : baseline.State.PlayedTicks;
            }
        }

        if (baseline is null)
        {
            // The character was not bound before the persistence phase ran. Refusing is the only safe
            // answer: a record projected without its identity and version would overwrite a newer row.
            _metrics?.Rejected();
            _logger.LogWarning(
                "A character snapshot for entity {EntityKey} was refused because no durable record is bound to it.",
                snapshot.Key);
            record = null!;
            tick = snapshot.Tick;
            return false;
        }

        var updatedAt = _timeProvider.GetUtcNow();

        // The projection is pure and runs outside the gate, so the tick never holds it over record copying.
        if (!CharacterSnapshotProjector.TryProject(
                baseline,
                in snapshot,
                updatedAt,
                out record,
                out var error,
                playedTicks))
        {
            _metrics?.ProjectionFailed();
            _logger.LogError(
                "The character snapshot of {CharacterId} could not be projected ({Error}); the last durable state is kept.",
                baseline.Id,
                error);
            record = null!;
            tick = snapshot.Tick;
            return false;
        }

        tick = snapshot.Tick;
        return true;
    }

    /// <summary>Applies one projected snapshot to the projection table and the save queue.</summary>
    private bool CommitSnapshot(EntityKey key, Tick tick, CharacterRecord record)
    {
        CharacterRecord durable;
        bool overlaid;
        lock (_stateGate)
        {
            // The projection is the freshest durable state the boundary knows, whether or not the queue below
            // accepts it. A drain that arrives later must write this record, not the session's selection state.
            _projected[key] = record;
            _projectedTicks[key] = tick.Value;
            UpdateEscrowOwnerRecordLocked(key, record);
            overlaid = TryOverlayEscrowLocked(key, record, out durable);
        }

        if (!overlaid)
        {
            _metrics?.Rejected();
            return false;
        }

        var queued = _queue.TryEnqueue(durable, CharacterSavePriority.Dirty, _tick);

        if (!queued)
        {
            _metrics?.Rejected();
            _logger.LogWarning(
                "The character persistence queue refused the dirty save of character {CharacterId}; the snapshot is retried on a later tick.",
                durable.Id);
            return false;
        }

        lock (_stateGate)
        {
            _played[key] = new PlayedClock(durable.State.PlayedTicks, tick.Value);
        }

        return true;
    }

    /// <inheritdoc />
    public bool TryRecordDrop(in ItemDropCustody drop)
    {
        if (Volatile.Read(ref _sealed) != 0
            || drop.GroundItem.IsEmpty
            || drop.Owner.IsEmpty
            || drop.Item.IsEmpty
            || drop.Amount <= 0
            || drop.MaxStack < 0
            || (uint)drop.Slot >= InventorySlotState.Capacity)
        {
            return false;
        }

        lock (_stateGate)
        {
            if (!_projected.ContainsKey(drop.Owner) && !_bindings.ContainsKey(drop.Owner))
            {
                return false;
            }

            if (_escrows.ContainsKey(drop.GroundItem) || HasStagedGroundLocked(drop.GroundItem))
            {
                return false;
            }

            if (!_stagingZone.IsEmpty)
            {
                if (!drop.Zone.Equals(_stagingZone))
                {
                    _logger.LogError(
                        "A drop in zone {DropZone} was offered while zone {StagingZone} had an open effect scope; the drop was refused.",
                        drop.Zone,
                        _stagingZone);
                    return false;
                }

                _stagedCustody.Add(StagedCustody.ForDrop(drop));
                return true;
            }

            return CommitDropLocked(in drop);
        }
    }

    /// <inheritdoc />
    public bool TryRecordPickup(in ItemPickupCustody pickup)
    {
        if (Volatile.Read(ref _sealed) != 0 || pickup.GroundItem.IsEmpty || pickup.Actor.IsEmpty)
        {
            return false;
        }

        lock (_stateGate)
        {
            if (!_projected.ContainsKey(pickup.Actor) && !_bindings.ContainsKey(pickup.Actor))
            {
                return false;
            }

            if (!TryResolveOwnerLocked(pickup.GroundItem, out var ownerKey))
            {
                // A loot stack or any other ground stack without a tracked drop has no second character:
                // the picker's own snapshot save is sufficient.
                return true;
            }

            var resolved = pickup with { Owner = ownerKey };
            if (!_stagingZone.IsEmpty)
            {
                if (!pickup.Zone.Equals(_stagingZone))
                {
                    _logger.LogError(
                        "A pickup in zone {PickupZone} was offered while zone {StagingZone} had an open effect scope; the pickup was refused.",
                        pickup.Zone,
                        _stagingZone);
                    return false;
                }

                _stagedCustody.Add(StagedCustody.ForPickup(resolved));
                return true;
            }

            return CommitPickupLocked(in resolved, ownerKey);
        }
    }

    /// <inheritdoc />
    public void DiscardGround(ZoneId zone, EntityKey groundItem)
    {
        if (groundItem.IsEmpty)
        {
            return;
        }

        lock (_stateGate)
        {
            if (!_escrows.ContainsKey(groundItem) && !HasStagedDropLocked(groundItem))
            {
                return;
            }

            if (!_stagingZone.IsEmpty)
            {
                if (zone.Equals(_stagingZone))
                {
                    _stagedCustody.Add(StagedCustody.ForDiscard(zone, groundItem));
                }

                return;
            }

            _escrows.Remove(groundItem);
        }
    }

    /// <summary>Records one drop as an escrow that keeps the stack durable with its owner.</summary>
    private bool CommitDropLocked(in ItemDropCustody drop)
    {
        if (!TryGetKnownRecordLocked(drop.Owner, out var ownerRecord)
            || _escrows.ContainsKey(drop.GroundItem))
        {
            return false;
        }

        var ownerRaw = BuildInventoryRecordLocked(
            drop.Owner,
            ownerRecord,
            drop.OwnerInventory,
            drop.OwnerEquipment,
            drop.Tick.Value);
        _escrows[drop.GroundItem] = new GroundEscrow(
            drop.Zone,
            drop.GroundItem,
            drop.Owner,
            ownerRecord.Id,
            drop.Slot,
            drop.Item,
            drop.Amount,
            drop.MaxStack,
            drop.Tick.Value,
            ownerRaw);
        return true;
    }

    /// <summary>Removes escrow custody and pairs the owner removal with the picker addition when different.</summary>
    private bool CommitPickupLocked(in ItemPickupCustody pickup, EntityKey ownerKey)
    {
        if (!_escrows.Remove(pickup.GroundItem, out var escrow))
        {
            // A same-tick staged drop was applied earlier in this commit only if it exists; no escrow means
            // there is nothing durable to move.
            return true;
        }

        if (ownerKey.Equals(pickup.Actor))
        {
            return true;
        }

        try
        {
            if (!TryGetKnownRecordLocked(pickup.Actor, out _)
                || !TryApplyInventoryStateLocked(pickup.Actor, pickup.ActorInventory, pickup.ActorEquipment, pickup.Tick.Value, out var actorRaw))
            {
                _escrows[pickup.GroundItem] = escrow;
                return false;
            }

            CharacterRecord ownerRaw;
            if (pickup.HasOwnerState && pickup.Owner.Equals(ownerKey))
            {
                var ownerBase = TryGetKnownRecordLocked(ownerKey, out var knownOwner)
                    ? knownOwner
                    : escrow.OwnerRecord;
                ownerRaw = BuildInventoryRecordLocked(
                    ownerKey,
                    ownerBase,
                    pickup.OwnerInventory,
                    pickup.OwnerEquipment,
                    pickup.Tick.Value);
            }
            else if (_projected.TryGetValue(ownerKey, out var currentOwner)
                && _projectedTicks.TryGetValue(ownerKey, out var projectedTick)
                && projectedTick >= escrow.DropTick)
            {
                var played = PlayedAtLocked(ownerKey, pickup.Tick.Value, currentOwner.State.PlayedTicks);
                ownerRaw = currentOwner.WithState(
                    currentOwner.State with { PlayedTicks = played },
                    currentOwner.ContentRevision,
                    _timeProvider.GetUtcNow(),
                    currentOwner.LastSeenAt);
            }
            else
            {
                // The dropper is not live (or never projected): the escrow keeps the latest raw owner record
                // so the pair save does not need a live dropper and the pickup is not refused after a drain.
                ownerRaw = escrow.OwnerRecord;
            }

            if (!TryOverlayEscrowLocked(ownerKey, ownerRaw, out var ownerDurable))
            {
                _escrows[pickup.GroundItem] = escrow;
                return false;
            }

            if (!TryOverlayEscrowLocked(pickup.Actor, actorRaw, out var actorDurable))
            {
                _escrows[pickup.GroundItem] = escrow;
                return false;
            }

            var json = string.Create(
                CultureInfo.InvariantCulture,
                $$"""{"schema":1,"item":"{{pickup.GroundItem}}","tick":{{pickup.Tick.Value}},"characters":["{{ownerRaw.Id}}","{{actorRaw.Id}}"]}""");
            var changeId = DeterministicChangeId(
                ItemCustodyChangeDomain,
                pickup.GroundItem.Value,
                pickup.Tick.Value);

            if (Volatile.Read(ref _sealed) != 0
                || !_worker.TryEnqueueJointSave(ownerDurable, actorDurable, "item.custody.pickup", json, changeId))
            {
                _metrics?.Rejected();
                _escrows[pickup.GroundItem] = escrow;
                return false;
            }

            _queue.Discard(ownerRaw.Id);
            _queue.Discard(actorRaw.Id);
            _projected[ownerKey] = ownerRaw;
            _projected[pickup.Actor] = actorRaw;
            _projectedTicks[ownerKey] = pickup.Tick.Value;
            _projectedTicks[pickup.Actor] = pickup.Tick.Value;
            MarkPlayedLocked(ownerKey, ownerRaw.State.PlayedTicks, pickup.Tick.Value);
            MarkPlayedLocked(pickup.Actor, actorRaw.State.PlayedTicks, pickup.Tick.Value);
            UpdateEscrowOwnerRecordLocked(ownerKey, ownerRaw);
            UpdateEscrowOwnerRecordLocked(pickup.Actor, actorRaw);
            return true;
        }
        catch
        {
            _escrows[pickup.GroundItem] = escrow;
            throw;
        }
    }

    /// <summary>Builds a new durable record from one participant's post-change inventory.</summary>
    private bool TryApplyInventoryStateLocked(
        EntityKey key,
        InventoryState inventory,
        EquipmentState? equipment,
        long tick,
        out CharacterRecord record)
    {
        if (!TryGetKnownRecordLocked(key, out var current))
        {
            record = null!;
            return false;
        }

        record = BuildInventoryRecordLocked(key, current, inventory, equipment, tick);
        return true;
    }

    /// <summary>Builds a record whose inventory, equipment, and played time are replaced.</summary>
    private CharacterRecord BuildInventoryRecordLocked(
        EntityKey key,
        CharacterRecord current,
        InventoryState inventory,
        EquipmentState? equipment,
        long tick)
    {
        return current.WithState(
            current.State with
            {
                Inventory = CharacterSnapshotProjector.ProjectInventory(inventory),
                Equipment = equipment is { } worn
                    ? CharacterSnapshotProjector.ProjectEquipment(worn)
                    : current.State.Equipment,
                PlayedTicks = PlayedAtLocked(key, tick, current.State.PlayedTicks),
            },
            current.ContentRevision,
            _timeProvider.GetUtcNow(),
            current.LastSeenAt);
    }

    /// <summary>Finds the current durable record of a bound or projected character.</summary>
    private bool TryGetKnownRecordLocked(EntityKey key, out CharacterRecord record)
    {
        if (_projected.TryGetValue(key, out record!))
        {
            return true;
        }

        if (_bindings.TryGetValue(key, out record!))
        {
            return true;
        }

        record = null!;
        return false;
    }

    /// <summary>Resolves the owner of a tracked ground stack from committed or staged custody.</summary>
    private bool TryResolveOwnerLocked(EntityKey groundItem, out EntityKey owner)
    {
        if (_escrows.TryGetValue(groundItem, out var escrow))
        {
            owner = escrow.OwnerKey;
            return true;
        }

        for (var index = _stagedCustody.Count - 1; index >= 0; index--)
        {
            var staged = _stagedCustody[index];
            if (!staged.GroundItem.Equals(groundItem))
            {
                continue;
            }

            if (staged.Kind == CustodyKind.Drop)
            {
                owner = staged.Drop.Owner;
                return true;
            }

            owner = EntityKey.Empty;
            return false;
        }

        owner = EntityKey.Empty;
        return false;
    }

    /// <summary>Determines whether a ground key is already pending in the staged custody list.</summary>
    private bool HasStagedGroundLocked(EntityKey groundItem)
    {
        for (var index = 0; index < _stagedCustody.Count; index++)
        {
            if (_stagedCustody[index].GroundItem.Equals(groundItem))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Determines whether a staged drop names a ground key.</summary>
    private bool HasStagedDropLocked(EntityKey groundItem)
    {
        for (var index = _stagedCustody.Count - 1; index >= 0; index--)
        {
            var staged = _stagedCustody[index];
            if (staged.GroundItem.Equals(groundItem))
            {
                return staged.Kind == CustodyKind.Drop;
            }
        }

        return false;
    }

    /// <summary>Applies active escrow stacks to a record before it is written.</summary>
    /// <returns>
    /// <see langword="true"/> when every active escrow of the owner fit into the record's inventory; when
    /// <see langword="false"/> the caller must not write the record because it would omit escrowed items.
    /// </returns>
    private bool TryOverlayEscrowLocked(EntityKey key, CharacterRecord record, out CharacterRecord durable)
    {
        durable = record;
        var any = false;
        foreach (var escrow in _escrows.Values)
        {
            if (escrow.OwnerKey.Equals(key))
            {
                any = true;
                break;
            }
        }

        if (!any)
        {
            return true;
        }

        var slots = new InventorySlotState[InventorySlotState.Capacity];
        foreach (var slot in record.State.Inventory)
        {
            if (slot.IsValid)
            {
                slots[slot.Slot] = slot;
            }
        }

        foreach (var escrow in _escrows.Values)
        {
            if (!escrow.OwnerKey.Equals(key))
            {
                continue;
            }

            if (!TryPlaceStack(slots, escrow.Slot, escrow.Item, escrow.Amount, escrow.MaxStack))
            {
                _logger.LogError(
                    "The dropped stack {Item} x{Amount} of character {CharacterId} could not be overlaid on its durable inventory because no slot or matching stack below the stack cap was free; the durable write is refused instead of omitting the active escrow.",
                    escrow.Item,
                    escrow.Amount,
                    escrow.OwnerCharacterId);
                return false;
            }
        }

        var builder = ImmutableArray.CreateBuilder<InventorySlotState>();
        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty)
            {
                builder.Add(slots[index]);
            }
        }

        durable = record.WithState(
            record.State with { Inventory = builder.ToImmutable() },
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
        return true;
    }

    /// <summary>Places a stack into the sparse slot scratch, respecting the stack cap.</summary>
    private static bool TryPlaceStack(
        InventorySlotState[] slots,
        int preferredSlot,
        ContentId<ItemDefinition> item,
        int amount,
        int maxStack)
    {
        // An unspecified cap (zero) keeps the legacy single-stack merge; the ground system always supplies
        // the authored stack cap from the item definition.
        var cap = maxStack > 0 ? maxStack : int.MaxValue;
        var remaining = amount;

        if ((uint)preferredSlot < (uint)slots.Length)
        {
            ref var original = ref slots[preferredSlot];
            if (original.IsEmpty)
            {
                var placed = Math.Min(remaining, cap);
                original = new InventorySlotState(preferredSlot, item, placed);
                remaining -= placed;
            }
            else if (original.Item.Equals(item) && original.Amount < cap)
            {
                var placed = Math.Min(remaining, cap - original.Amount);
                original = new InventorySlotState(original.Slot, item, original.Amount + placed);
                remaining -= placed;
            }
        }

        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            var slot = slots[index];
            if (slot.IsEmpty || !slot.Item.Equals(item) || slot.Amount >= cap)
            {
                continue;
            }

            var placed = Math.Min(remaining, cap - slot.Amount);
            slots[index] = new InventorySlotState(slot.Slot, item, slot.Amount + placed);
            remaining -= placed;
        }

        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            if (!slots[index].IsEmpty)
            {
                continue;
            }

            var placed = Math.Min(remaining, cap);
            slots[index] = new InventorySlotState(index, item, placed);
            remaining -= placed;
        }

        return remaining == 0;
    }

    /// <summary>Removes active escrow stacks from a loaded record so a live ground stack is not duplicated.</summary>
    private CharacterRecord RemoveEscrowFromLoadedLocked(CharacterRecord record)
    {
        var any = false;
        foreach (var escrow in _escrows.Values)
        {
            if (escrow.OwnerCharacterId == record.Id)
            {
                any = true;
                break;
            }
        }

        if (!any)
        {
            return record;
        }

        var slots = new InventorySlotState[InventorySlotState.Capacity];
        foreach (var slot in record.State.Inventory)
        {
            if (slot.IsValid)
            {
                slots[slot.Slot] = slot;
            }
        }

        foreach (var escrow in _escrows.Values)
        {
            if (escrow.OwnerCharacterId != record.Id)
            {
                continue;
            }

            var remaining = escrow.Amount;
            if ((uint)escrow.Slot < (uint)slots.Length)
            {
                var slot = slots[escrow.Slot];
                if (!slot.IsEmpty && slot.Item.Equals(escrow.Item))
                {
                    var take = Math.Min(slot.Amount, remaining);
                    remaining -= take;
                    slots[escrow.Slot] = slot.Amount == take
                        ? default
                        : new InventorySlotState(slot.Slot, slot.Item, slot.Amount - take);
                }
            }

            for (var index = slots.Length - 1; index >= 0 && remaining > 0; index--)
            {
                var slot = slots[index];
                if (slot.IsEmpty || !slot.Item.Equals(escrow.Item))
                {
                    continue;
                }

                var take = Math.Min(slot.Amount, remaining);
                remaining -= take;
                slots[index] = slot.Amount == take
                    ? default
                    : new InventorySlotState(slot.Slot, slot.Item, slot.Amount - take);
            }

            if (remaining > 0)
            {
                _logger.LogError(
                    "The loaded record of character {CharacterId} could not remove {Remaining} of the escrowed {Item} while its ground stack is still live.",
                    record.Id,
                    remaining,
                    escrow.Item);
            }
        }

        var builder = ImmutableArray.CreateBuilder<InventorySlotState>();
        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty)
            {
                builder.Add(slots[index]);
            }
        }

        return record.WithState(
            record.State with { Inventory = builder.ToImmutable() },
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
    }

    /// <summary>Keeps the escrow's copy of the owner record current with the latest raw durable state.</summary>
    private void UpdateEscrowOwnerRecordLocked(EntityKey key, CharacterRecord record)
    {
        foreach (var escrow in _escrows.Values)
        {
            if (escrow.OwnerKey.Equals(key))
            {
                escrow.OwnerRecord = record;
            }
        }
    }

    /// <summary>Releases every escrow owned by a zone that was discarded or restarted.</summary>
    /// <param name="zone">The zone being torn down.</param>
    /// <remarks>
    /// The ground entities of the zone are destroyed with its world, so custody cannot outlive it: a stale
    /// escrow key would later be subtracted from or overlaid on a reconnect and duplicate the stack. Each
    /// released stack is returned to its owner's durable record, because the non-durable ground stack is gone
    /// and stopping before pickup conserves the item with its owner.
    /// </remarks>
    public void ReleaseZoneEscrows(ZoneId zone)
    {
        if (zone.IsEmpty)
        {
            return;
        }

        lock (_stateGate)
        {
            _escrowScratch.Clear();
            foreach (var escrow in _escrows.Values)
            {
                if (escrow.Zone.Equals(zone))
                {
                    _escrowScratch.Add(escrow);
                }
            }

            for (var index = 0; index < _escrowScratch.Count; index++)
            {
                var escrow = _escrowScratch[index];
                _escrows.Remove(escrow.GroundKey);

                var ownerKey = escrow.OwnerKey;
                if (!_projected.TryGetValue(ownerKey, out var baseRecord))
                {
                    // A binding loaded before the drop still carries the original stack; the escrow's raw
                    // record is the post-drop state, so merging onto it returns exactly the dropped amount.
                    baseRecord = escrow.OwnerRecord;
                }

                var slots = new InventorySlotState[InventorySlotState.Capacity];
                foreach (var slot in baseRecord.State.Inventory)
                {
                    if (slot.IsValid)
                    {
                        slots[slot.Slot] = slot;
                    }
                }

                if (!TryPlaceStack(slots, escrow.Slot, escrow.Item, escrow.Amount, escrow.MaxStack))
                {
                    _logger.LogError(
                        "Releasing zone {ZoneId} could not return the dropped stack {Item} x{Amount} of character {CharacterId} to its owner because the inventory is full.",
                        zone,
                        escrow.Item,
                        escrow.Amount,
                        escrow.OwnerCharacterId);
                    continue;
                }

                var builder = ImmutableArray.CreateBuilder<InventorySlotState>();
                for (var slotIndex = 0; slotIndex < slots.Length; slotIndex++)
                {
                    if (!slots[slotIndex].IsEmpty)
                    {
                        builder.Add(slots[slotIndex]);
                    }
                }

                var returned = baseRecord.WithState(
                    baseRecord.State with { Inventory = builder.ToImmutable() },
                    baseRecord.ContentRevision,
                    baseRecord.UpdatedAt,
                    baseRecord.LastSeenAt);
                if (_bindings.ContainsKey(ownerKey))
                {
                    _bindings[ownerKey] = returned;
                }

                if (_projected.ContainsKey(ownerKey) || _bindings.ContainsKey(ownerKey))
                {
                    _projected[ownerKey] = returned;
                }
            }

            _escrowScratch.Clear();
        }
    }

    /// <summary>Builds a deterministic non-empty change identity for an outbox record.</summary>
    private static Guid DeterministicChangeId(ulong domain, Guid identity, long tick)
    {
        Span<byte> bytes = stackalloc byte[16];
        _ = identity.TryWriteBytes(bytes);
        return BuildChangeId(domain, bytes, tick);
    }

    /// <summary>Builds a deterministic non-empty change identity for an outbox record.</summary>
    private static Guid DeterministicChangeId(ulong domain, ulong identity, long tick)
    {
        Span<byte> bytes = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes, identity);
        return BuildChangeId(domain, bytes, tick);
    }

    /// <summary>Mixes a domain, identity, and tick into a versioned non-empty GUID.</summary>
    private static Guid BuildChangeId(ulong domain, ReadOnlySpan<byte> identity, long tick)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        var hash = offsetBasis;
        for (var index = 0; index < identity.Length; index++)
        {
            hash = (hash ^ identity[index]) * prime;
        }

        hash = (hash ^ domain) * prime;
        hash = (hash ^ unchecked((ulong)tick)) * prime;

        var second = hash;
        second ^= second >> 30;
        second *= 0xBF58476D1CE4E5B9UL;
        second ^= second >> 27;
        second *= 0x94D049BB133111EBUL;
        second ^= second >> 31;

        Span<byte> bytes = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes, hash);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], second);
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x70);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    /// <summary>Reads the played total of a character at one authoritative tick.</summary>
    private long PlayedAtLocked(EntityKey key, long tick, long fallback) =>
        _played.TryGetValue(key, out var clock)
            ? clock.TotalTicks + Math.Max(0, tick - clock.SavedAtTick)
            : fallback;

    /// <inheritdoc />
    /// <remarks>
    /// Refuses, which cancels the trade, when either character cannot be saved. An accepted trade is written
    /// as one transaction with both characters. Inside a zone effect scope the record is staged, preflighted
    /// before <c>EndTick</c>, and applied only after the zone tick commits (ADR-069).
    /// </remarks>
    public bool TryRecord(in TradeJournalEntry entry)
    {
        if (Volatile.Read(ref _sealed) != 0)
        {
            return false;
        }

        CharacterRecord first;
        CharacterRecord second;
        string json;

        lock (_stateGate)
        {
            if (Volatile.Read(ref _sealed) != 0
                || !TryApplyTrade(entry, entry.ParticipantA, entry.InventoryA, entry.EquipmentA, out first)
                || !TryApplyTrade(entry, entry.ParticipantB, entry.InventoryB, entry.EquipmentB, out second))
            {
                return false;
            }

            json = string.Create(
                CultureInfo.InvariantCulture,
                $$"""{"trade":"{{entry.Trade}}","tick":{{entry.Tick.Value}},"characters":["{{first.Id}}","{{second.Id}}"]}""");
            _pendingTrades[entry.Trade] = new PendingTrade(
                DeterministicChangeId(TradeChangeDomain, entry.Trade.Value, entry.Tick.Value),
                entry.ParticipantA,
                entry.ParticipantB,
                first.Id,
                second.Id,
                _tick.Value,
                _tick.Value,
                enqueued: false,
                _stagingZone);
        }

        if (!_stagingZone.IsEmpty)
        {
            _stagedTrades.Add(new StagedTrade(entry, first, second, json));
            return true;
        }

        if (!CommitTrade(in entry, first, second, json))
        {
            return false;
        }

        return true;
    }

    /// <summary>Hands one validated trade to the worker and updates the retained projections.</summary>
    private bool CommitTrade(
        in TradeJournalEntry entry,
        CharacterRecord first,
        CharacterRecord second,
        string json)
    {
        lock (_stateGate)
        {
            UpdateEscrowOwnerRecordLocked(entry.ParticipantA, first);
            UpdateEscrowOwnerRecordLocked(entry.ParticipantB, second);
            if (!TryOverlayEscrowLocked(entry.ParticipantA, first, out var firstDurable)
                || !TryOverlayEscrowLocked(entry.ParticipantB, second, out var secondDurable))
            {
                _metrics?.Rejected();
                _pendingTrades.Remove(entry.Trade);
                return false;
            }

            var changeId = _pendingTrades.TryGetValue(entry.Trade, out var known)
                ? known.ChangeId
                : DeterministicChangeId(TradeChangeDomain, entry.Trade.Value, entry.Tick.Value);
            if (Volatile.Read(ref _sealed) != 0
                || !_worker.TryEnqueueJointSave(firstDurable, secondDurable, "trade.committed", json, changeId))
            {
                _metrics?.Rejected();
                _pendingTrades.Remove(entry.Trade);
                return false;
            }

            // Anything still queued here predates the trade.
            _queue.Discard(first.Id);
            _queue.Discard(second.Id);
            _projected[entry.ParticipantA] = first;
            _projected[entry.ParticipantB] = second;
            _projectedTicks[entry.ParticipantA] = entry.Tick.Value;
            _projectedTicks[entry.ParticipantB] = entry.Tick.Value;
            MarkPlayedLocked(entry.ParticipantA, first.State.PlayedTicks, entry.Tick.Value);
            MarkPlayedLocked(entry.ParticipantB, second.State.PlayedTicks, entry.Tick.Value);

            if (_pendingTrades.TryGetValue(entry.Trade, out var pending))
            {
                pending.Enqueued = true;
                pending.EnqueuedTick = _tick.Value;
                pending.LastLoggedTick = _tick.Value;
            }
            else
            {
                _pendingTrades[entry.Trade] = new PendingTrade(
                    changeId,
                    entry.ParticipantA,
                    entry.ParticipantB,
                    first.Id,
                    second.Id,
                    _tick.Value,
                    _tick.Value,
                    enqueued: true,
                    ZoneId.Empty);
            }

            return true;
        }
    }

    /// <summary>Reports whether a trade has reached durable storage.</summary>
    /// <param name="trade">The trade identity.</param>
    /// <returns><see langword="true"/> once the worker no longer holds the pair.</returns>
    public bool IsStored(TradeId trade)
    {
        lock (_stateGate)
        {
            return !_pendingTrades.ContainsKey(trade);
        }
    }

    /// <inheritdoc />
    public void BeginZoneEffects(ZoneId zone)
    {
        if (zone.IsEmpty)
        {
            throw new ArgumentException("A zone effect scope must name a real zone.", nameof(zone));
        }

        if (!_stagingZone.IsEmpty)
        {
            throw new InvalidOperationException("A zone effect scope is already open.");
        }

        _stagedSnapshots.Clear();
        _stagedTrades.Clear();
        _stagedCustody.Clear();
        _stagingZone = zone;
    }

    /// <inheritdoc />
    public void PrepareZoneEffects()
    {
        if (_stagingZone.IsEmpty)
        {
            return;
        }

        if (Volatile.Read(ref _sealed) != 0)
        {
            throw CommitRefusal(
                $"The staged effects of zone {_stagingZone} cannot be prepared because the persistence boundary is sealed.");
        }

        for (var index = 0; index < _stagedTrades.Count; index++)
        {
            StagedTrade trade = _stagedTrades[index];
            if (trade.First.Id == trade.Second.Id)
            {
                throw CommitRefusal(
                    $"The staged trade {trade.Entry.Trade} of zone {_stagingZone} names character {trade.First.Id} on both sides and cannot be committed.");
            }
        }

        var pairPickups = 0;
        lock (_stateGate)
        {
            for (var index = 0; index < _stagedCustody.Count; index++)
            {
                var staged = _stagedCustody[index];
                if (staged.Kind == CustodyKind.Drop)
                {
                    if (!_projected.ContainsKey(staged.Drop.Owner) && !_bindings.ContainsKey(staged.Drop.Owner))
                    {
                        throw CommitRefusal(
                            $"The staged drop of ground item {staged.GroundItem} in zone {_stagingZone} names an owner without a durable binding and cannot be committed.");
                    }

                    continue;
                }

                if (staged.Kind != CustodyKind.Pickup)
                {
                    continue;
                }

                var pickup = staged.Pickup;
                if (!_projected.ContainsKey(pickup.Actor) && !_bindings.ContainsKey(pickup.Actor))
                {
                    throw CommitRefusal(
                        $"The staged pickup of ground item {staged.GroundItem} in zone {_stagingZone} names a picker without a durable binding and cannot be committed.");
                }

                if (pickup.Owner.IsEmpty || pickup.Owner.Equals(pickup.Actor))
                {
                    continue;
                }

                // The owner may already have drained and unbound; the escrow carries the latest raw owner
                // record, so the pair does not require a live binding here.
                pairPickups++;
            }
        }

        var pairs = _stagedTrades.Count + pairPickups;
        if (pairs > 0 && !_worker.CanEnqueueTrades(pairs))
        {
            throw CommitRefusal(
                $"The persistence worker cannot accept {pairs} staged pair save(s) from zone {_stagingZone}; the tick is refused before any durable effect is applied.");
        }
    }

    /// <inheritdoc />
    public void CommitZoneEffects()
    {
        if (_stagingZone.IsEmpty)
        {
            return;
        }

        var zone = _stagingZone;
        _stagingZone = ZoneId.Empty;

        try
        {
            // Ground items move before trades in the global-domain phase, so their custody effects commit
            // first; a refusal still aborts before any trade or snapshot is handed to the worker.
            for (var index = 0; index < _stagedCustody.Count; index++)
            {
                var staged = _stagedCustody[index];
                bool committed;
                lock (_stateGate)
                {
                    if (staged.Kind == CustodyKind.Drop)
                    {
                        var drop = staged.Drop;
                        committed = CommitDropLocked(in drop);
                    }
                    else if (staged.Kind == CustodyKind.Pickup)
                    {
                        var pickup = staged.Pickup;
                        committed = CommitPickupLocked(in pickup, pickup.Owner);
                    }
                    else
                    {
                        committed = DiscardEscrowLocked(staged.GroundItem);
                    }
                }

                if (!committed)
                {
                    _logger.LogError(
                        "A staged item custody effect for ground item {GroundItem} in zone {ZoneId} was refused when its zone committed; the tick is aborted.",
                        staged.GroundItem,
                        zone);
                    throw CommitRefusal(
                        $"The staged item custody effect for ground item {staged.GroundItem} of zone {zone} was refused when its zone committed; the zone tick must not commit.");
                }
            }

            // Trades are recorded in the global-domain phase and snapshots in the persistence phase, so this
            // is the same order the effects would have been applied in without staging.
            for (var index = 0; index < _stagedTrades.Count; index++)
            {
                var trade = _stagedTrades[index];
                var entry = trade.Entry;
                if (!CommitTrade(in entry, trade.First, trade.Second, trade.Json))
                {
                    _logger.LogError(
                        "The staged trade of {TradeId} in zone {ZoneId} was refused when its zone committed; the tick is aborted so the applied trade is discarded.",
                        entry.Trade,
                        zone);
                    throw CommitRefusal(
                        $"The staged trade {entry.Trade} of zone {zone} was refused when its zone committed; the zone tick must not commit.");
                }
            }

            for (var index = 0; index < _stagedSnapshots.Count; index++)
            {
                var snapshot = _stagedSnapshots[index];
                if (!CommitSnapshot(snapshot.Key, snapshot.Tick, snapshot.Record))
                {
                    // The snapshot system already marked this row clean when the staged enqueue returned
                    // true, so the refusal is reported back to its own zone's snapshot system for a degraded
                    // retry on a later tick.
                    RecordRefusal(snapshot.Zone, snapshot.Key, snapshot.Handle);
                    _logger.LogWarning(
                        "The staged snapshot of entity {EntityKey} in zone {ZoneId} was refused when its zone committed; the snapshot system is told so it retries and reports the character degraded.",
                        snapshot.Key,
                        snapshot.Zone);
                }
            }
        }
        finally
        {
            _stagedTrades.Clear();
            _stagedSnapshots.Clear();
            _stagedCustody.Clear();
        }
    }

    /// <inheritdoc />
    public bool TryTakeRefusal(ZoneId zone, out EntityKey key, out EntityHandle handle)
    {
        if (!_refusedSnapshots.TryGetValue(zone, out var queue) || queue.Count == 0)
        {
            if (queue is not null)
            {
                _refusedSnapshots.Remove(zone);
            }

            key = EntityKey.Empty;
            handle = EntityHandle.None;
            return false;
        }

        StagedSnapshotRefusal refusal = queue.Dequeue();
        if (queue.Count == 0)
        {
            _refusedSnapshots.Remove(zone);
        }

        key = refusal.Key;
        handle = refusal.Handle;
        return true;
    }

    /// <inheritdoc />
    public void DiscardZoneEffects()
    {
        for (var index = 0; index < _stagedTrades.Count; index++)
        {
            var trade = _stagedTrades[index].Entry.Trade;
            if (_pendingTrades.TryGetValue(trade, out var pending) && !pending.Enqueued)
            {
                _pendingTrades.Remove(trade);
            }
        }

        _stagedTrades.Clear();
        _stagedSnapshots.Clear();
        _stagedCustody.Clear();
        _stagingZone = ZoneId.Empty;
    }

    /// <summary>Queues one deferred refusal for the zone whose snapshot system must retry it.</summary>
    private void RecordRefusal(ZoneId zone, EntityKey key, EntityHandle handle)
    {
        if (!_refusedSnapshots.TryGetValue(zone, out var queue))
        {
            queue = new Queue<StagedSnapshotRefusal>();
            _refusedSnapshots.Add(zone, queue);
        }

        queue.Enqueue(new StagedSnapshotRefusal(key, handle));
    }

    /// <summary>Creates a commit refusal tagged with the owning boundary for the pipeline's fault report.</summary>
    private static InvalidOperationException CommitRefusal(string message)
    {
        var exception = new InvalidOperationException(message);
        exception.Data[SystemGraph.FaultedSystemKey] = "PersistenceCommit";
        return exception;
    }

    /// <summary>Removes an escrowed stack when its ground entity expired without a pickup.</summary>
    private bool DiscardEscrowLocked(EntityKey groundItem)
    {
        _escrows.Remove(groundItem);
        return true;
    }

    private bool TryApplyTrade(
        in TradeJournalEntry entry,
        EntityKey key,
        InventoryState inventory,
        EquipmentState? equipment,
        out CharacterRecord record)
    {
        if (!_projected.TryGetValue(key, out var current) && !_bindings.TryGetValue(key, out current))
        {
            record = null!;
            return false;
        }

        var playedTicks = PlayedAtLocked(key, entry.Tick.Value, current.State.PlayedTicks);

        record = current.WithState(
            current.State with
            {
                Inventory = CharacterSnapshotProjector.ProjectInventory(inventory),
                Equipment = equipment is { } worn
                    ? CharacterSnapshotProjector.ProjectEquipment(worn)
                    : current.State.Equipment,
                PlayedTicks = playedTicks,
            },
            current.ContentRevision,
            _timeProvider.GetUtcNow(),
            current.LastSeenAt);
        return true;
    }

    /// <summary>Advances the played-time clock of a participant after its durable state was accepted.</summary>
    private void MarkPlayedLocked(EntityKey key, long totalTicks, long tick)
    {
        if (_bindings.ContainsKey(key) || _played.ContainsKey(key))
        {
            _played[key] = new PlayedClock(totalTicks, tick);
        }
    }

    /// <inheritdoc />
    public PersistencePumpResult Pump(Tick tick)
    {
        if (Volatile.Read(ref _sealed) != 0)
        {
            return new PersistencePumpResult(0, _queue.Count, 0, IsDegraded);
        }

        BeginTick(tick);

        var enqueued = 0;
        var rejected = 0;

        lock (_handoverGate)
        {
            var collected = _queue.CollectDue(tick, _due);

            for (var index = 0; index < collected; index++)
            {
                var request = _due[index];

                if (_worker.TryEnqueue(request.Record, request.Priority <= CharacterSavePriority.Disconnect))
                {
                    enqueued++;
                    _metrics?.Enqueued();
                    continue;
                }

                // Backpressure, not loss: keep the snapshot and try again on the next tick.
                _queue.TryRequeue(request.Record, request.Priority);
                rejected++;
                _metrics?.Rejected();
            }
        }

        UpdatePendingTrades(tick);

        var depth = _queue.Count;
        _metrics?.RecordQueueDepth(depth);

        return new PersistencePumpResult(enqueued, depth, rejected, IsDegraded);
    }

    /// <summary>Stops accepting snapshots, hands every pending save to the worker, and flushes it.</summary>
    /// <param name="timeout">The flush deadline, or <see langword="null"/> for the worker default.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="true"/> when every snapshot was written before the deadline.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    /// <remarks>
    /// This is the only place that awaits persistence, and it runs during shutdown on the host thread, never
    /// on the tick thread.
    /// </remarks>
    public async Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _sealed, 1) != 0)
        {
            _logger.LogWarning("The character persistence boundary was already flushed; the second flush is ignored.");
            return _queue.Count == 0 && !IsDegraded;
        }

        DrainQueueIntoWorker();

        var flushed = await _worker.FlushAsync(timeout, cancellationToken).ConfigureAwait(false);
        var complete = flushed && _queue.Count == 0;

        _metrics?.Flushed(complete);

        if (!complete)
        {
            Volatile.Write(ref _degraded, 1);
            _logger.LogError(
                "The character persistence flush did not complete; {Pending} snapshot(s) are still pending and the server is unhealthy.",
                _queue.Count);
        }

        return complete;
    }

    /// <summary>Discards every retained projection of one character.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <remarks>
    /// <para>
    /// A rebind is the only place a stale projection can become reachable again, and a character has at most
    /// one binding at a time, so scanning the retained entries is both correct and rare.
    /// </para>
    /// <para>
    /// The caller must hold <see cref="_stateGate"/>; the scan enumerates the projection table a draining
    /// session may otherwise mutate.
    /// </para>
    /// </remarks>
    private void DiscardProjectionLocked(Guid characterId)
    {
        if (_projected.Count == 0)
        {
            return;
        }

        _projectedScratch.Clear();

        foreach (var pair in _projected)
        {
            if (pair.Value.Id == characterId)
            {
                _projectedScratch.Add(pair.Key);
            }
        }

        for (var index = 0; index < _projectedScratch.Count; index++)
        {
            _projected.Remove(_projectedScratch[index]);
            _projectedTicks.Remove(_projectedScratch[index]);
        }

        _projectedScratch.Clear();
    }

    /// <summary>Determines whether a character is named by a not-yet-stored joint save.</summary>
    private bool HasPendingTradeLocked(Guid characterId)
    {
        foreach (var pending in _pendingTrades.Values)
        {
            if (pending.FirstId == characterId || pending.SecondId == characterId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Marks stored pairs done and logs a pair that stays unstored past the threshold.</summary>
    private void UpdatePendingTrades(Tick tick)
    {
        if (_pendingTrades.Count == 0)
        {
            return;
        }

        _pendingTradeScratch.Clear();
        lock (_stateGate)
        {
            foreach (var pair in _pendingTrades)
            {
                var trade = pair.Key;
                var pending = pair.Value;
                if (!pending.Enqueued)
                {
                    continue;
                }

                if (!_worker.IsJointSavePending(pending.ChangeId))
                {
                    _pendingTradeScratch.Add(trade);
                    continue;
                }

                var elapsed = tick.Value - pending.EnqueuedTick;
                if (elapsed >= _stuckTradeTicks && tick.Value - pending.LastLoggedTick >= _stuckTradeTicks)
                {
                    pending.LastLoggedTick = tick.Value;
                    _logger.LogError(
                        "The joint save of trade {TradeId} for characters {FirstCharacterId} and {SecondCharacterId} has not been stored after {ElapsedTicks} ticks (threshold {ThresholdTicks}); the trade completion stays withheld while the pair is retried.",
                        trade,
                        pending.FirstId,
                        pending.SecondId,
                        elapsed,
                        _stuckTradeTicks);
                }
            }

            for (var index = 0; index < _pendingTradeScratch.Count; index++)
            {
                _pendingTrades.Remove(_pendingTradeScratch[index]);
            }

            _pendingTradeScratch.Clear();
        }
    }

    /// <summary>Reads the authoritative tick the boundary is at, on any thread.</summary>
    /// <returns>A consistent snapshot of the tick the tick thread last began.</returns>
    /// <remarks>
    /// <see cref="Tick"/> is a value type, so a cross-thread read outside the state gate could observe a torn
    /// value; the drain path resolves played time and debounce origins through here instead.
    /// </remarks>
    private Tick CurrentTick()
    {
        lock (_stateGate)
        {
            return _tick;
        }
    }

    /// <summary>Updates the played-time total of a durable record.</summary>
    /// <param name="record">The record whose document is copied.</param>
    /// <param name="playedTicks">The new total; it must not be negative.</param>
    /// <returns>The same record when the total is unchanged, otherwise a record with the new total.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="playedTicks"/> is negative.</exception>
    private static CharacterRecord WithPlayedTicks(CharacterRecord record, long playedTicks)
    {
        if (playedTicks == record.State.PlayedTicks)
        {
            return record;
        }

        return record.WithState(
            record.State with { PlayedTicks = playedTicks },
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
    }

    /// <summary>Hands every pending snapshot to the worker at shutdown priority.</summary>
    private void DrainQueueIntoWorker()
    {
        while (true)
        {
            var collected = _queue.CollectAll(_flushBuffer);

            if (collected == 0)
            {
                return;
            }

            var accepted = 0;

            for (var index = 0; index < collected; index++)
            {
                var request = _flushBuffer[index];

                if (_worker.TryEnqueue(request.Record, disconnectPriority: true))
                {
                    accepted++;
                    _metrics?.Enqueued();
                    continue;
                }

                _queue.TryRequeue(request.Record, CharacterSavePriority.Shutdown);
                _metrics?.Rejected();
            }

            if (accepted == 0)
            {
                // The worker refuses everything: stop instead of spinning and let the flush fail visibly.
                Volatile.Write(ref _degraded, 1);
                return;
            }
        }
    }

    /// <summary>One dropped ground stack held durably by its owner until it is picked up or removed.</summary>
    private sealed class GroundEscrow(
        ZoneId zone,
        EntityKey groundKey,
        EntityKey ownerKey,
        Guid ownerCharacterId,
        int slot,
        ContentId<ItemDefinition> item,
        int amount,
        int maxStack,
        long dropTick,
        CharacterRecord ownerRecord)
    {
        /// <summary>The zone that owns the dropped ground entity.</summary>
        public ZoneId Zone { get; } = zone;

        /// <summary>The durable key of the ground entity.</summary>
        public EntityKey GroundKey { get; } = groundKey;

        /// <summary>The durable identity of the owner.</summary>
        public EntityKey OwnerKey { get; } = ownerKey;

        /// <summary>The durable character identity of the owner.</summary>
        public Guid OwnerCharacterId { get; } = ownerCharacterId;

        /// <summary>The inventory slot the stack came from.</summary>
        public int Slot { get; } = slot;

        /// <summary>The dropped item.</summary>
        public ContentId<ItemDefinition> Item { get; } = item;

        /// <summary>The dropped amount.</summary>
        public int Amount { get; } = amount;

        /// <summary>The item's stack cap at the drop, or zero when the caller supplied none.</summary>
        public int MaxStack { get; } = maxStack;

        /// <summary>The authoritative tick of the drop.</summary>
        public long DropTick { get; } = dropTick;

        /// <summary>
        /// The latest raw durable record of the owner: never contains this escrow's stack, so a pickup can
        /// pair the owner's removal even after the owner drained and unbound.
        /// </summary>
        public CharacterRecord OwnerRecord { get; set; } = ownerRecord;
    }

    /// <summary>The staged item custody operation kind.</summary>
    private enum CustodyKind
    {
        /// <summary>A drop that creates custody of the stack.</summary>
        Drop = 0,

        /// <summary>A pickup that moves custody to the picker.</summary>
        Pickup = 1,

        /// <summary>A ground removal that releases custody.</summary>
        Discard = 2,
    }

    /// <summary>One item custody effect waiting for its zone tick to commit.</summary>
    private readonly record struct StagedCustody(
        CustodyKind Kind,
        ItemDropCustody Drop,
        ItemPickupCustody Pickup,
        ZoneId Zone,
        EntityKey GroundItem)
    {
        /// <summary>Stages one drop.</summary>
        public static StagedCustody ForDrop(in ItemDropCustody drop) =>
            new(CustodyKind.Drop, drop, default, drop.Zone, drop.GroundItem);

        /// <summary>Stages one pickup.</summary>
        public static StagedCustody ForPickup(in ItemPickupCustody pickup) =>
            new(CustodyKind.Pickup, default, pickup, pickup.Zone, pickup.GroundItem);

        /// <summary>Stages one ground removal.</summary>
        public static StagedCustody ForDiscard(ZoneId zone, EntityKey groundItem) =>
            new(CustodyKind.Discard, default, default, zone, groundItem);
    }

    /// <summary>One joint save the worker accepted but has not yet reported stored.</summary>
    private sealed class PendingTrade(
        Guid changeId,
        EntityKey participantA,
        EntityKey participantB,
        Guid firstId,
        Guid secondId,
        long enqueuedTick,
        long lastLoggedTick,
        bool enqueued,
        ZoneId stagedZone)
    {
        /// <summary>The identity of the outbox change record this pair is written with.</summary>
        public Guid ChangeId { get; } = changeId;

        /// <summary>The durable identity of the first participant.</summary>
        public EntityKey ParticipantA { get; } = participantA;

        /// <summary>The durable identity of the second participant.</summary>
        public EntityKey ParticipantB { get; } = participantB;

        /// <summary>The durable identity of the first stored character.</summary>
        public Guid FirstId { get; } = firstId;

        /// <summary>The durable identity of the second stored character.</summary>
        public Guid SecondId { get; } = secondId;

        /// <summary>The tick the pair was enqueued at.</summary>
        public long EnqueuedTick { get; set; } = enqueuedTick;

        /// <summary>The last tick a stuck-pair log was written.</summary>
        public long LastLoggedTick { get; set; } = lastLoggedTick;

        /// <summary>Whether the pair has been handed to the worker.</summary>
        public bool Enqueued { get; set; } = enqueued;

        /// <summary>The staged zone when not yet committed, or <see cref="ZoneId.Empty"/>.</summary>
        public ZoneId StagedZone { get; } = stagedZone;
    }

    /// <summary>The authoritative played-time total of a character through one tick.</summary>
    /// <param name="TotalTicks">The total played ticks already recorded for the character.</param>
    /// <param name="SavedAtTick">The authoritative tick the total is current through.</param>
    private readonly record struct PlayedClock(long TotalTicks, long SavedAtTick);

    /// <summary>A projected character snapshot waiting for its zone tick to commit.</summary>
    private readonly record struct StagedSnapshot(
        EntityKey Key,
        EntityHandle Handle,
        ZoneId Zone,
        Tick Tick,
        CharacterRecord Record);

    /// <summary>A staged snapshot whose commit was refused and must be retried by its zone's snapshot system.</summary>
    private readonly record struct StagedSnapshotRefusal(EntityKey Key, EntityHandle Handle);

    /// <summary>A validated trade record waiting for its zone tick to commit.</summary>
    private readonly record struct StagedTrade(
        TradeJournalEntry Entry,
        CharacterRecord First,
        CharacterRecord Second,
        string Json);
}
