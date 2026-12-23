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
/// so a disconnect must not write it over a fresher save. One custody entry per character retains the latest
/// raw durable state and played-time clock; a drain prefers it until a successful drain consumes it. The
/// entry outlives the binding, because the tick releases a disconnecting observer before the session drain
/// enqueues its save.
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
/// <b>Ground-item custody:</b> there is one entry per character and one joint-save ledger. The raw record of
/// an entry never contains any stack that the character still owns in custody: a dropped stack stays in a
/// ground-stack ledger, and only the durable form written on a save overlays those stacks back onto the raw
/// record in drop order. A drop updates the raw record immediately, a pickup by another character writes one
/// pair transaction, a released zone keeps its stacks as released overlays until the next load consumes
/// them, an expired stack stays as a removal marker that a load subtracts from the older row until a save
/// consumes it, and a load reconciles the row with the live ledger through <see cref="ILiveItemCustodyLoad"/>.
/// </para>
/// <para>
/// <b>Threading</b> (ADR-055 shutdown order, W7-H review W-1): the tick thread owns projection and custody,
/// but a session drain runs on its own thread and reads and consumes entries and played-time clocks. One
/// gate covers every access. Lock order is <c>_handoverGate -&gt; _stateGate -&gt; queue/worker</c>:
/// <see cref="_stateGate"/> may be held across a non-blocking queue or worker enqueue so a pair or pickup
/// computes, enqueues, and only then mutates state without a drain observing half of it. It is never held
/// across an await or blocking I/O.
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
    /// Guards every custody entry, ground stack, pending pair, and projection table.
    /// </summary>
    /// <remarks>
    /// The tick thread writes these tables, while a session drain and a character load read or mutate them
    /// on their own threads, so leaving them unguarded is a data race on a plain dictionary. One gate covers
    /// every access. Lock order is <c>_handoverGate -&gt; _stateGate -&gt; queue/worker</c>. The gate may be
    /// held across a non-blocking queue or worker enqueue: a pair must compute its durables, enqueue, and
    /// only then update the entries without a drain observing a half-committed pair. It is never held across
    /// an await or blocking I/O.
    /// </remarks>
    private readonly Lock _stateGate = new();

    /// <summary>Held while due saves move to the worker, so none is ever in neither place.</summary>
    private readonly Lock _handoverGate = new();

    private readonly Dictionary<EntityKey, CharacterEntry> _entriesByKey = [];
    private readonly Dictionary<Guid, CharacterEntry> _entriesByCharacter = [];
    private readonly Dictionary<EntityKey, GroundStack> _stacksByGround = [];
    private readonly Dictionary<Guid, List<GroundStack>> _stacksByOwner = [];
    private readonly Dictionary<Guid, PendingPair> _pendingPairs = [];
    private readonly List<Guid> _pendingPairScratch = [];

    private readonly CharacterSaveRequest[] _due;
    private readonly CharacterSaveRequest[] _flushBuffer;
    private readonly List<StagedSnapshot> _stagedSnapshots = [];
    private readonly List<StagedTrade> _stagedTrades = [];
    private readonly List<StagedCustody> _stagedCustody = [];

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

    /// <summary>Owners named by a staged drop still waiting for their zone tick to commit.</summary>
    /// <remarks>Guarded by <see cref="_stateGate"/>; keeps a concurrent drain from pruning the owner entry.</remarks>
    private readonly HashSet<EntityKey> _pinnedDropOwners = [];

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

    /// <summary>The number of characters whose identity is currently bound to a durable record.</summary>
    /// <remarks>Read under the state gate: a drain may unbind a character on another thread.</remarks>
    public int BoundCharacterCount
    {
        get
        {
            lock (_stateGate)
            {
                var count = 0;
                foreach (var entry in _entriesByCharacter.Values)
                {
                    if (entry.Bound)
                    {
                        count++;
                    }
                }

                return count;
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
            _entriesByCharacter.TryGetValue(record.Id, out var entry);

            if (entry is not null
                && entry.Bound
                && entry.Key.Equals(key)
                && entry.Raw.Id == record.Id
                && entry.Raw.Version == record.Version)
            {
                return false;
            }

            if (entry is null)
            {
                entry = new CharacterEntry(record.Id, key);
                _entriesByCharacter[record.Id] = entry;
            }
            else if (!entry.Key.Equals(key))
            {
                if (_entriesByKey.TryGetValue(entry.Key, out var previous)
                    && ReferenceEquals(previous, entry))
                {
                    _entriesByKey.Remove(entry.Key);
                }

                entry.Key = key;
            }

            if (_entriesByKey.TryGetValue(key, out var occupant) && !ReferenceEquals(occupant, entry))
            {
                if (_entriesByCharacter.TryGetValue(occupant.CharacterId, out var byCharacter)
                    && ReferenceEquals(byCharacter, occupant))
                {
                    _entriesByCharacter.Remove(occupant.CharacterId);
                }

                occupant.Bound = false;
            }

            _entriesByKey[key] = entry;

            var wasBound = entry.Bound;
            entry.Raw = record;
            entry.RawTick = _tick.Value;
            entry.Bound = true;
            entry.Revision++;
            entry.ProjectionConsumed = false;

            if (!wasBound || entry.Played is null)
            {
                // A rebind starts a fresh clock from the loaded record; a bound character keeps the running
                // accumulator so a second Ensure cannot reset played time.
                entry.Played = new PlayedClock(record.State.PlayedTicks, _tick.Value);
            }

            return true;
        }
    }

    /// <summary>Releases the binding of a character that left the world.</summary>
    /// <param name="key">The entity key the session bound.</param>
    /// <returns><see langword="true"/> when a binding was released.</returns>
    /// <remarks>
    /// The entry is kept while it owns custody, has a pending pair, or still carries the projection the
    /// session drain must write; only then is it pruned. The drain save consumes the projection.
    /// </remarks>
    public bool UnbindCharacter(EntityKey key)
    {
        lock (_stateGate)
        {
            if (!_entriesByKey.TryGetValue(key, out var entry) || !entry.Bound)
            {
                return false;
            }

            entry.Bound = false;
            entry.Revision++;
            PruneEntryLocked(entry);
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
            if (!_entriesByCharacter.TryGetValue(characterId, out var entry) || !entry.Bound)
            {
                return false;
            }

            entry.Bound = false;
            entry.Revision++;
            PruneEntryLocked(entry);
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
                if (_entriesByCharacter.TryGetValue(characterId, out var entry) && entry.Bound)
                {
                    return true;
                }

                if (HasPendingPairLocked(characterId))
                {
                    return true;
                }

                // Lock order is _handoverGate -> _stateGate -> queue/worker: both checks are non-blocking.
                return _queue.Contains(characterId) || _worker.HasPending(characterId);
            }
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
    /// <b>Which record is written.</b> The entry's raw state is preferred until a successful drain consumes
    /// it: the session snapshot carries the state the character had when it was <i>selected</i>, and
    /// writing that on disconnect would silently roll the row back over a fresher save. The snapshot's own
    /// record is used only when the retained projection was already consumed. The owned ground stacks are
    /// overlaid exactly once on whichever raw record is written.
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

        // The gate is held across the non-blocking queue enqueue (lock order _stateGate -> queue) so a
        // pickup or trade cannot land between reading the raw record and consuming the projection.
        lock (_stateGate)
        {
            _entriesByKey.TryGetValue(snapshot.Key, out var entry);

            // An entry that owns custody stacks keeps its raw record as the baseline even after a
            // drain consumed the projection: the raw record excludes every owned stack, while the
            // selection-time snapshot could still contain a dropped stack and duplicate it on overlay.
            var raw = entry is not null
                && (!entry.ProjectionConsumed || OwnsAnyStackLocked(entry.CharacterId))
                ? entry.Raw
                : snapshot.Record;

            if (entry is not null)
            {
                long total;
                if (entry.Played is { } clock)
                {
                    var elapsed = _tick.Value - clock.SavedAtTick;
                    total = elapsed > 0 ? clock.TotalTicks + elapsed : clock.TotalTicks;
                }
                else
                {
                    total = raw.State.PlayedTicks;
                }

                // Played time is monotonic even when the record falls back to a selection snapshot.
                raw = WithPlayedTicks(raw, Math.Max(total, entry.Raw.State.PlayedTicks));
            }

            var characterId = entry?.CharacterId ?? raw.Id;
            if (!TryOverlayStacksCore(raw, GetOwnerStacksLocked(characterId), excluded: null, out var record, logFailure: true))
            {
                _metrics?.Rejected();
                return false;
            }

            if (!TryEnqueueRecord(record, priority))
            {
                // The projection is retained, not consumed: the queue refused the save, and a retry still
                // has to write the freshest simulated state instead of the session's selection-time record.
                return false;
            }

            if (entry is not null)
            {
                entry.ProjectionConsumed = true;

                // Keep the retained raw state in sync with the played total the accepted save carries, so
                // a later pickup pair or load that advances from entry.Raw cannot write an older total over
                // this stored drain record.
                entry.Raw = WithPlayedTicks(entry.Raw, raw.State.PlayedTicks);
                entry.Revision++;

                if (entry.Bound)
                {
                    entry.Played = new PlayedClock(raw.State.PlayedTicks, _tick.Value);
                }
                else
                {
                    // The drain is the last save of an unbound character; it stops accruing played time.
                    entry.Played = null;
                }
            }

            ConsumeRemovedStacksLocked(characterId);
            if (entry is not null)
            {
                PruneEntryLocked(entry);
            }

            return true;
        }
    }

    /// <summary>
    /// Queues the freshest retained raw record for an administrative save-all without consuming the drain
    /// projection.
    /// </summary>
    /// <param name="snapshot">The active session snapshot that names the character.</param>
    /// <returns><see langword="true"/> when the record was queued.</returns>
    /// <remarks>
    /// Save-all is a checkpoint of the durable state that already exists in custody, not the disconnect
    /// save. It therefore writes the entry's retained raw record (with played time and owned ground stacks
    /// overlaid) but leaves <see cref="CharacterEntry.ProjectionConsumed"/> unset: a second save-all still
    /// sees the fresh record, and a later drain still consumes the projection as its own save. A character
    /// that was never bound falls back to the snapshot's record.
    /// </remarks>
    public bool RequestSaveAll(Characters.CharacterSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_stateGate)
        {
            _entriesByKey.TryGetValue(snapshot.Key, out var entry);
            if (entry is null)
            {
                _entriesByCharacter.TryGetValue(snapshot.CharacterId, out entry);
            }

            var raw = entry?.Raw ?? snapshot.Record;
            if (entry is not null)
            {
                long total;
                if (entry.Played is { } clock)
                {
                    var elapsed = _tick.Value - clock.SavedAtTick;
                    total = elapsed > 0 ? clock.TotalTicks + elapsed : clock.TotalTicks;
                }
                else
                {
                    total = raw.State.PlayedTicks;
                }

                raw = WithPlayedTicks(raw, Math.Max(total, entry.Raw.State.PlayedTicks));
            }

            var characterId = entry?.CharacterId ?? raw.Id;
            if (!TryOverlayStacksCore(raw, GetOwnerStacksLocked(characterId), excluded: null, out var record, logFailure: true))
            {
                _metrics?.Rejected();
                return false;
            }

            // Deliberately do not touch ProjectionConsumed, Raw, Played, or custody stacks: the drain owns
            // consuming the projection, and a checkpoint must be repeatable and leave that state intact.
            return TryEnqueueRecord(record, CharacterSavePriority.Disconnect);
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

        if (!TryEnqueueRecord(record, priority))
        {
            return false;
        }

        lock (_stateGate)
        {
            ConsumeRemovedStacksLocked(record.Id);
            PruneByIdLocked(record.Id);
        }

        return true;
    }

    /// <summary>Hands one raw record to the save queue under the sealed check.</summary>
    private bool TryEnqueueRecord(CharacterRecord record, CharacterSavePriority priority)
    {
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

    /// <summary>Validates a snapshot and projects it onto the bound raw record.</summary>
    private bool TryProjectSnapshot(
        in SimulationSnapshot snapshot,
        out CharacterRecord record,
        out Tick tick)
    {
        CharacterRecord? baseline = null;
        long playedTicks = 0;

        lock (_stateGate)
        {
            if (_entriesByKey.TryGetValue(snapshot.Key, out var entry) && entry.Bound)
            {
                baseline = entry.Raw;
                playedTicks = entry.Played is { } clock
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

    /// <summary>Applies one projected snapshot to the entry and the save queue.</summary>
    private bool CommitSnapshot(EntityKey key, Tick tick, CharacterRecord record)
    {
        CharacterRecord durable;
        Guid characterId;

        lock (_stateGate)
        {
            _entriesByKey.TryGetValue(key, out var entry);
            if (entry is null)
            {
                _entriesByCharacter.TryGetValue(record.Id, out entry);
            }

            characterId = entry?.CharacterId ?? record.Id;

            if (entry is not null && tick.Value < entry.RawTick)
            {
                // A stale pre-drop projection must never replace the post-drop raw state: overlaying the
                // ground stack on a record that still contains it would duplicate the item.
                _metrics?.Rejected();
                _logger.LogWarning(
                    "A character snapshot of {CharacterId} for tick {SnapshotTick} is older than the retained raw state at tick {RawTick}; the stale snapshot was refused.",
                    characterId,
                    tick.Value,
                    entry.RawTick);
                return false;
            }

            if (!TryOverlayStacksCore(
                    record,
                    GetOwnerStacksLocked(characterId),
                    excluded: null,
                    out durable,
                    logFailure: true))
            {
                _metrics?.Rejected();
                return false;
            }

            if (entry is null)
            {
                entry = new CharacterEntry(record.Id, key);
                _entriesByKey[key] = entry;
                _entriesByCharacter[entry.CharacterId] = entry;
            }

            entry.Raw = record;
            entry.RawTick = tick.Value;
            entry.Revision++;
            entry.ProjectionConsumed = false;
            entry.Played = new PlayedClock(record.State.PlayedTicks, tick.Value);
        }

        if (!TryEnqueueRecord(durable, CharacterSavePriority.Dirty))
        {
            _metrics?.Rejected();
            _logger.LogWarning(
                "The character persistence queue refused the dirty save of character {CharacterId}; the snapshot is retried on a later tick.",
                characterId);
            return false;
        }

        lock (_stateGate)
        {
            ConsumeRemovedStacksLocked(characterId);
            PruneByIdLocked(characterId);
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
            || drop.MaxStack <= 0
            || (uint)drop.Slot >= InventorySlotState.Capacity)
        {
            return false;
        }

        lock (_stateGate)
        {
            if (!_entriesByKey.ContainsKey(drop.Owner))
            {
                return false;
            }

            if (_stacksByGround.ContainsKey(drop.GroundItem) || HasStagedGroundLocked(drop.GroundItem))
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

                _pinnedDropOwners.Add(drop.Owner);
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
            if (!_entriesByKey.TryGetValue(pickup.Actor, out var actor))
            {
                return false;
            }

            CharacterEntry? pairOwner = null;
            if (_stacksByGround.TryGetValue(pickup.GroundItem, out var stack))
            {
                if (stack.Phase != GroundStackPhase.OnGround)
                {
                    return false;
                }

                if (!_entriesByCharacter.TryGetValue(stack.OwnerCharacterId, out pairOwner))
                {
                    _logger.LogError(
                        "The ground stack {GroundItem} owned by character {CharacterId} has no custody entry; the pickup was refused as an invariant violation.",
                        pickup.GroundItem,
                        stack.OwnerCharacterId);
                    return false;
                }
            }
            else if (TryGetStagedDropLocked(pickup.GroundItem, out var stagedDrop))
            {
                if (!_entriesByKey.TryGetValue(stagedDrop.Owner, out pairOwner))
                {
                    _logger.LogError(
                        "The staged drop of ground item {GroundItem} owned by character {CharacterId} has no custody entry; the pickup was refused as an invariant violation.",
                        pickup.GroundItem,
                        stagedDrop.Owner);
                    return false;
                }
            }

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

                AddStagedPickupPairLocked(pickup, actor, pairOwner);
                _stagedCustody.Add(StagedCustody.ForPickup(pickup));
                return true;
            }

            AddStagedPickupPairLocked(pickup, actor, pairOwner);
            return CommitPickupLocked(in pickup);
        }
    }

    /// <summary>Registers a staged pending pair for a pickup between two characters.</summary>
    private void AddStagedPickupPairLocked(
        in ItemPickupCustody pickup,
        CharacterEntry actor,
        CharacterEntry? owner)
    {
        if (owner is null || owner.CharacterId == actor.CharacterId)
        {
            return;
        }

        var changeId = DeterministicChangeId(
            ItemCustodyChangeDomain,
            pickup.GroundItem.Value,
            pickup.Tick.Value);
        _pendingPairs[changeId] = new PendingPair(
            changeId,
            tradeId: null,
            owner.Key,
            actor.Key,
            owner.Raw.Id,
            actor.Raw.Id,
            PendingPairState.Staged,
            _tick.Value,
            _tick.Value);
    }

    /// <summary>Finds the latest staged custody operation for one ground key and whether it is a drop.</summary>
    private bool TryGetStagedDropLocked(EntityKey groundItem, out ItemDropCustody drop)
    {
        for (var index = _stagedCustody.Count - 1; index >= 0; index--)
        {
            var staged = _stagedCustody[index];
            if (!staged.GroundItem.Equals(groundItem))
            {
                continue;
            }

            if (staged.Kind == CustodyKind.Drop)
            {
                drop = staged.Drop;
                return true;
            }

            break;
        }

        drop = default;
        return false;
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
            if (!_stacksByGround.ContainsKey(groundItem) && !HasStagedDropLocked(groundItem))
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

            if (_stacksByGround.TryGetValue(groundItem, out var stack))
            {
                _ = DiscardStackLocked(stack);
            }
        }
    }

    /// <summary>Records one drop as raw post-drop state plus an on-ground custody stack.</summary>
    private bool CommitDropLocked(in ItemDropCustody drop)
    {
        if (!_entriesByKey.TryGetValue(drop.Owner, out var owner)
            || _stacksByGround.ContainsKey(drop.GroundItem)
            || drop.MaxStack <= 0)
        {
            return false;
        }

        var raw = BuildInventoryRecordLocked(
            owner,
            owner.Raw,
            drop.OwnerInventory,
            drop.OwnerEquipment,
            drop.Tick.Value);

        owner.Raw = raw;
        owner.RawTick = drop.Tick.Value;
        owner.Revision++;
        owner.ProjectionConsumed = false;

        var stack = new GroundStack(
            drop.Zone,
            drop.GroundItem,
            drop.Owner,
            owner.CharacterId,
            drop.Slot,
            drop.Item,
            drop.Amount,
            drop.MaxStack,
            drop.Tick.Value,
            GroundStackPhase.OnGround);

        _stacksByGround[drop.GroundItem] = stack;
        if (!_stacksByOwner.TryGetValue(owner.CharacterId, out var stacks))
        {
            stacks = [];
            _stacksByOwner[owner.CharacterId] = stacks;
        }

        stacks.Add(stack);
        return true;
    }

    /// <summary>Applies one pickup: self pickups update the owner, other pickers pair both sides.</summary>
    private bool CommitPickupLocked(in ItemPickupCustody pickup)
    {
        if (!_entriesByKey.TryGetValue(pickup.Actor, out var actor))
        {
            return false;
        }

        if (!_stacksByGround.TryGetValue(pickup.GroundItem, out var stack))
        {
            // A loot stack or any other ground stack without a tracked drop has no second character:
            // update the picker's raw state and let its normal save carry it.
            UpdateEntryRawLocked(
                actor,
                BuildInventoryRecordLocked(actor, actor.Raw, pickup.ActorInventory, pickup.ActorEquipment, pickup.Tick.Value),
                pickup.Tick.Value);
            actor.Revision++;
            return true;
        }

        if (stack.Phase != GroundStackPhase.OnGround)
        {
            return false;
        }

        if (!_entriesByCharacter.TryGetValue(stack.OwnerCharacterId, out var owner))
        {
            _logger.LogError(
                "The ground stack {GroundItem} owned by character {CharacterId} has no custody entry; the pickup was refused as an invariant violation.",
                pickup.GroundItem,
                stack.OwnerCharacterId);
            return false;
        }

        if (actor.CharacterId == owner.CharacterId)
        {
            var raw = BuildInventoryRecordLocked(
                actor,
                actor.Raw,
                pickup.ActorInventory,
                pickup.ActorEquipment,
                pickup.Tick.Value);
            UpdateEntryRawLocked(actor, raw, pickup.Tick.Value);
            RemoveStackFromLedgerLocked(stack);
            actor.Revision++;
            PruneEntryLocked(actor);
            return true;
        }

        var ownerRaw = pickup.HasOwnerState
            && (pickup.Owner.Equals(stack.OwnerKey) || pickup.Owner.Equals(owner.Key))
            ? BuildInventoryRecordLocked(
                owner,
                owner.Raw,
                pickup.OwnerInventory,
                pickup.OwnerEquipment,
                pickup.Tick.Value)
            : AdvancePlayedRecordLocked(owner, owner.Raw, pickup.Tick.Value);

        var actorRaw = BuildInventoryRecordLocked(
            actor,
            actor.Raw,
            pickup.ActorInventory,
            pickup.ActorEquipment,
            pickup.Tick.Value);

        if (!TryOverlayStacksCore(
                ownerRaw,
                GetOwnerStacksLocked(owner.CharacterId),
                excluded: stack,
                out var ownerDurable,
                logFailure: true)
            || !TryOverlayStacksCore(
                actorRaw,
                GetOwnerStacksLocked(actor.CharacterId),
                excluded: null,
                out var actorDurable,
                logFailure: true))
        {
            _metrics?.Rejected();
            var failedChangeId = DeterministicChangeId(
                ItemCustodyChangeDomain,
                pickup.GroundItem.Value,
                pickup.Tick.Value);
            RemoveStagedPendingPairLocked(failedChangeId);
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
            RemoveStagedPendingPairLocked(changeId);
            return false;
        }

        // Accepted: apply the state change only now, so a refusal leaves every entry and stack untouched.
        _queue.Discard(ownerRaw.Id);
        _queue.Discard(actorRaw.Id);
        UpdateEntryRawLocked(owner, ownerRaw, pickup.Tick.Value);
        UpdateEntryRawLocked(actor, actorRaw, pickup.Tick.Value);
        MarkPlayedLocked(owner, ownerRaw.State.PlayedTicks, pickup.Tick.Value);
        MarkPlayedLocked(actor, actorRaw.State.PlayedTicks, pickup.Tick.Value);
        RemoveStackFromLedgerLocked(stack);

        if (_pendingPairs.TryGetValue(changeId, out var pending))
        {
            pending.State = PendingPairState.Enqueued;
            pending.EnqueuedTick = _tick.Value;
            pending.LastLoggedTick = _tick.Value;
        }
        else
        {
            _pendingPairs[changeId] = new PendingPair(
                changeId,
                tradeId: null,
                owner.Key,
                actor.Key,
                ownerRaw.Id,
                actorRaw.Id,
                PendingPairState.Enqueued,
                _tick.Value,
                _tick.Value);
        }

        owner.Revision++;
        actor.Revision++;
        ConsumeRemovedStacksLocked(owner.CharacterId);
        ConsumeRemovedStacksLocked(actor.CharacterId);
        PruneEntryLocked(owner);
        PruneEntryLocked(actor);
        return true;
    }

    /// <summary>Updates one entry's raw state and drain readiness after an accepted custody change.</summary>
    private void UpdateEntryRawLocked(CharacterEntry entry, CharacterRecord raw, long tick)
    {
        entry.Raw = raw;
        entry.RawTick = tick;
        entry.ProjectionConsumed = false;
    }

    /// <summary>Builds a new durable record from one entry's raw state and post-change components.</summary>
    private CharacterRecord BuildInventoryRecordLocked(
        CharacterEntry entry,
        InventoryState inventory,
        EquipmentState? equipment,
        long tick) =>
        BuildInventoryRecord(entry.Raw, entry.Played, inventory, equipment, tick);

    /// <summary>Builds a new durable record from a supplied current raw state and post-change components.</summary>
    private CharacterRecord BuildInventoryRecordLocked(
        CharacterEntry entry,
        CharacterRecord current,
        InventoryState inventory,
        EquipmentState? equipment,
        long tick) =>
        BuildInventoryRecord(current, entry.Played, inventory, equipment, tick);

    /// <summary>Builds a durable record from a baseline raw state and a played clock.</summary>
    private CharacterRecord BuildInventoryRecord(
        CharacterRecord current,
        PlayedClock? played,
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
                PlayedTicks = PlayedAt(played, tick, current.State.PlayedTicks),
            },
            current.ContentRevision,
            _timeProvider.GetUtcNow(),
            current.LastSeenAt);
    }

    /// <summary>Builds a copy of a raw state with played time advanced to one tick.</summary>
    private CharacterRecord AdvancePlayedRecordLocked(CharacterEntry entry, CharacterRecord current, long tick) =>
        AdvancePlayedRecord(current, entry.Played, tick);

    /// <summary>Builds a copy of a raw state with played time advanced to one tick.</summary>
    private CharacterRecord AdvancePlayedRecord(CharacterRecord current, PlayedClock? played, long tick)
    {
        var total = PlayedAt(played, tick, current.State.PlayedTicks);
        if (total == current.State.PlayedTicks)
        {
            return current;
        }

        return current.WithState(
            current.State with { PlayedTicks = total },
            current.ContentRevision,
            _timeProvider.GetUtcNow(),
            current.LastSeenAt);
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

    /// <summary>Returns the owned ground stacks of a character, or <see langword="null"/> when it owns none.</summary>
    private List<GroundStack>? GetOwnerStacksLocked(Guid characterId) =>
        _stacksByOwner.TryGetValue(characterId, out var stacks) ? stacks : null;

    /// <summary>Applies every owned ground stack, in drop order, to a raw record before a durable write.</summary>
    /// <param name="raw">The raw record, which excludes every owned custody stack.</param>
    /// <param name="stacks">The owned stacks in drop order, or <see langword="null"/> when none.</param>
    /// <param name="excluded">A stack being removed by the operation, or <see langword="null"/>.</param>
    /// <param name="durable">The overlaid record when every stack fits.</param>
    /// <param name="logFailure">Whether a failure is logged as an invariant error.</param>
    /// <returns><see langword="true"/> when every stack fit; <see langword="false"/> refuses the operation.</returns>
    private bool TryOverlayStacksCore(
        CharacterRecord raw,
        List<GroundStack>? stacks,
        GroundStack? excluded,
        out CharacterRecord durable,
        bool logFailure)
    {
        durable = raw;
        if (stacks is null || stacks.Count == 0)
        {
            return true;
        }

        var slots = new InventorySlotState[InventorySlotState.Capacity];
        foreach (var slot in raw.State.Inventory)
        {
            if (slot.IsValid)
            {
                slots[slot.Slot] = slot;
            }
        }

        var any = false;
        for (var index = 0; index < stacks.Count; index++)
        {
            var stack = stacks[index];
            if (stack.Phase == GroundStackPhase.Removed || ReferenceEquals(stack, excluded))
            {
                continue;
            }

            any = true;
            if (!TryPlaceStack(slots, stack.Slot, stack.Item, stack.Amount, stack.MaxStack))
            {
                if (logFailure)
                {
                    _logger.LogError(
                        "The dropped stack {Item} x{Amount} of character {CharacterId} could not be overlaid on its durable inventory because no slot or matching stack below the stack cap was free; the durable write is refused instead of omitting the active escrow.",
                        stack.Item,
                        stack.Amount,
                        stack.OwnerCharacterId);
                }

                return false;
            }
        }

        if (!any)
        {
            return true;
        }

        var builder = ImmutableArray.CreateBuilder<InventorySlotState>();
        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty)
            {
                builder.Add(slots[index]);
            }
        }

        durable = raw.WithState(
            raw.State with { Inventory = builder.ToImmutable() },
            raw.ContentRevision,
            raw.UpdatedAt,
            raw.LastSeenAt);
        return true;
    }

    /// <summary>Places a stack into the sparse slot scratch, respecting a positive stack cap.</summary>
    private static bool TryPlaceStack(
        InventorySlotState[] slots,
        int preferredSlot,
        ContentId<ItemDefinition> item,
        int amount,
        int maxStack)
    {
        if (maxStack <= 0 || amount <= 0)
        {
            return false;
        }

        var cap = maxStack;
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

    /// <summary>Removes live on-ground custody amounts from a loaded durable record.</summary>
    private CharacterRecord SubtractStacksFromRecord(
        CharacterRecord record,
        List<GroundStack>? stacks,
        bool logShortfall)
    {
        if (stacks is null || stacks.Count == 0)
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

        for (var stackIndex = 0; stackIndex < stacks.Count; stackIndex++)
        {
            var stack = stacks[stackIndex];
            var remaining = stack.Amount;

            if ((uint)stack.Slot < (uint)slots.Length)
            {
                var slot = slots[stack.Slot];
                if (!slot.IsEmpty && slot.Item.Equals(stack.Item))
                {
                    var take = Math.Min(slot.Amount, remaining);
                    remaining -= take;
                    slots[stack.Slot] = slot.Amount == take
                        ? default
                        : new InventorySlotState(slot.Slot, slot.Item, slot.Amount - take);
                }
            }

            for (var index = slots.Length - 1; index >= 0 && remaining > 0; index--)
            {
                var slot = slots[index];
                if (slot.IsEmpty || !slot.Item.Equals(stack.Item))
                {
                    continue;
                }

                var take = Math.Min(slot.Amount, remaining);
                remaining -= take;
                slots[index] = slot.Amount == take
                    ? default
                    : new InventorySlotState(slot.Slot, slot.Item, slot.Amount - take);
            }

            if (remaining > 0 && logShortfall)
            {
                _logger.LogError(
                    "The loaded record of character {CharacterId} could not remove {Remaining} of the escrowed {Item} while its ground stack is still live.",
                    record.Id,
                    remaining,
                    stack.Item);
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

    /// <summary>Releases every ground stack of a zone as a released custody overlay.</summary>
    /// <param name="zone">The zone being torn down.</param>
    /// <remarks>
    /// The ground entities of the zone are destroyed with its world, so the stacks can no longer be picked
    /// up. They are never returned to a live inventory here and never removed: returning them can fail on a
    /// full inventory and writing them into a projected record lets the next snapshot overwrite them. The
    /// ledger keeps them in the released phase, every later durable write overlays them in drop order, a
    /// live owner in another zone keeps the stack durable, and the next load consumes it from the row that
    /// already contains the overlay.
    /// </remarks>
    public void ReleaseZoneEscrows(ZoneId zone)
    {
        if (zone.IsEmpty)
        {
            return;
        }

        lock (_stateGate)
        {
            foreach (var stack in _stacksByGround.Values)
            {
                if (stack.Zone.Equals(zone) && stack.Phase == GroundStackPhase.OnGround)
                {
                    stack.Phase = GroundStackPhase.Released;
                }
            }
        }
    }

    /// <inheritdoc />
    public ItemCustodyLoadTicket BeginLoad(Guid characterId)
    {
        if (characterId == Guid.Empty)
        {
            return default;
        }

        lock (_stateGate)
        {
            _entriesByCharacter.TryGetValue(characterId, out var entry);
            return new ItemCustodyLoadTicket(characterId, entry, entry?.Revision ?? 0);
        }
    }

    /// <inheritdoc />
    public CharacterRecord CompleteLoad(in ItemCustodyLoadTicket ticket, CharacterRecord loaded)
    {
        ArgumentNullException.ThrowIfNull(loaded);

        lock (_stateGate)
        {
            var characterId = loaded.Id;
            _entriesByCharacter.TryGetValue(characterId, out var current);

            if (current is null && ticket.Entry is null)
            {
                return loaded;
            }

            var unchanged = current is not null
                && ticket.Entry is not null
                && ReferenceEquals(current, ticket.Entry)
                && current.Revision == ticket.Revision;
            var onGround = CollectPhaseLocked(characterId, GroundStackPhase.OnGround);
            var released = CollectPhaseLocked(characterId, GroundStackPhase.Released);
            var removed = CollectPhaseLocked(characterId, GroundStackPhase.Removed);

            if (unchanged)
            {
                // The row already contains both phases through the save overlay. Remove the stacks that
                // are still on the ground and the expired removal markers, keep the released stacks in
                // the row, and consume the released ones. Removed markers stay until a durable save
                // carries the removal so a repeated load cannot resurrect the expired stack.
                var unchangedResult = SubtractStacksFromRecord(loaded, onGround, logShortfall: true);
                if (removed is not null)
                {
                    unchangedResult = SubtractStacksFromRecord(unchangedResult, removed, logShortfall: false);
                }

                unchangedResult = EnsurePlayedAtLeast(unchangedResult, current!.Raw.State.PlayedTicks);
                ConsumeReleasedStacksLocked(characterId);
                UpdateEntryFromLoadLocked(current!, unchangedResult);
                return unchangedResult;
            }

            var source = current ?? ticket.Entry!;
            var sourceRaw = EnsurePlayedAtLeast(source.Raw, loaded.State.PlayedTicks);

            // The raw record excludes every owned custody stack. Overlay only the released stacks, which
            // belong back in the world inventory; the on-ground stacks stay live in the world.
            var result = sourceRaw;
            if (released is { Count: > 0 })
            {
                if (!TryOverlayStacksCore(sourceRaw, released, excluded: null, out var withReleased, logFailure: false))
                {
                    // Adding the released stacks to the raw state does not fit a full inventory. Do not
                    // fall back to the older database row: that could discard state that changed while
                    // the read was in flight (for example a pickup). Keep the live source state and leave
                    // the released stacks owed in the ledger for a later load or save with room.
                    _logger.LogError(
                        "The released ground stacks of character {CharacterId} could not be overlaid on the live state captured while its row was loading; the live state is kept and the released stacks remain owed.",
                        characterId);
                    if (current is not null)
                    {
                        UpdateEntryFromLoadLocked(current, sourceRaw);
                    }

                    return sourceRaw;
                }

                result = withReleased;
            }

            result = EnsurePlayedAtLeast(result, loaded.State.PlayedTicks);
            ConsumeReleasedStacksLocked(characterId);
            if (current is not null)
            {
                UpdateEntryFromLoadLocked(current, result);
            }

            return result;
        }
    }

    /// <summary>Returns a record with at least a floor of played ticks.</summary>
    private static CharacterRecord EnsurePlayedAtLeast(CharacterRecord record, long floor) =>
        record.State.PlayedTicks >= floor ? record : WithPlayedTicks(record, floor);

    /// <summary>Collects the owned stacks in one custody phase.</summary>
    private List<GroundStack>? CollectPhaseLocked(Guid ownerId, GroundStackPhase phase)
    {
        if (!_stacksByOwner.TryGetValue(ownerId, out var stacks))
        {
            return null;
        }

        List<GroundStack>? collected = null;
        for (var index = 0; index < stacks.Count; index++)
        {
            if (stacks[index].Phase == phase)
            {
                (collected ??= []).Add(stacks[index]);
            }
        }

        return collected;
    }

    /// <summary>Removes every released stack of a character from the ledger after a load consumed it.</summary>
    private void ConsumeReleasedStacksLocked(Guid ownerId)
    {
        if (!_stacksByOwner.TryGetValue(ownerId, out var stacks))
        {
            return;
        }

        for (var index = stacks.Count - 1; index >= 0; index--)
        {
            var stack = stacks[index];
            if (stack.Phase != GroundStackPhase.Released)
            {
                continue;
            }

            stacks.RemoveAt(index);
            if (_stacksByGround.TryGetValue(stack.GroundKey, out var current)
                && ReferenceEquals(current, stack))
            {
                _stacksByGround.Remove(stack.GroundKey);
            }
        }

        if (stacks.Count == 0)
        {
            _stacksByOwner.Remove(ownerId);
        }
    }

    /// <summary>Updates an entry from a completed load and marks it as the freshest raw state.</summary>
    private void UpdateEntryFromLoadLocked(CharacterEntry entry, CharacterRecord record)
    {
        entry.Raw = record;
        entry.RawTick = _tick.Value;
        entry.Revision++;
        entry.ProjectionConsumed = false;
    }

    /// <summary>Removes one stack from the ground index while keeping it in its owner's list.</summary>
    private void RemoveFromGroundIndexLocked(GroundStack stack)
    {
        if (_stacksByGround.TryGetValue(stack.GroundKey, out var current)
            && ReferenceEquals(current, stack))
        {
            _stacksByGround.Remove(stack.GroundKey);
        }
    }

    /// <summary>Removes one stack from both custody indexes.</summary>
    private void RemoveStackFromLedgerLocked(GroundStack stack)
    {
        RemoveFromGroundIndexLocked(stack);

        if (_stacksByOwner.TryGetValue(stack.OwnerCharacterId, out var stacks))
        {
            stacks.Remove(stack);
            if (stacks.Count == 0)
            {
                _stacksByOwner.Remove(stack.OwnerCharacterId);
            }
        }
    }

    /// <summary>Consumes expired-stack removal markers after a durable save excluded them.</summary>
    private void ConsumeRemovedStacksLocked(Guid ownerId)
    {
        if (!_stacksByOwner.TryGetValue(ownerId, out var stacks))
        {
            return;
        }

        for (var index = stacks.Count - 1; index >= 0; index--)
        {
            var stack = stacks[index];
            if (stack.Phase != GroundStackPhase.Removed)
            {
                continue;
            }

            RemoveFromGroundIndexLocked(stack);
            stacks.RemoveAt(index);
        }

        if (stacks.Count == 0)
        {
            _stacksByOwner.Remove(ownerId);
        }
    }

    /// <summary>Marks an on-ground stack expired without losing its durable removal marker.</summary>
    private bool DiscardStackLocked(GroundStack stack)
    {
        if (stack.Phase != GroundStackPhase.OnGround)
        {
            return true;
        }

        if (!_entriesByCharacter.TryGetValue(stack.OwnerCharacterId, out var owner))
        {
            RemoveStackFromLedgerLocked(stack);
            return true;
        }

        // The item expired on the ground but an older durable row still has it through the custody
        // overlay. Keep a removal marker in the ownership list (never overlaid again) so the next
        // load subtracts it from that row and a durable save consumes the marker.
        RemoveFromGroundIndexLocked(stack);
        stack.Phase = GroundStackPhase.Removed;
        owner.Revision++;
        owner.ProjectionConsumed = false;
        PruneEntryLocked(owner);
        return true;
    }

    /// <summary>Removes an on-ground stack by ground key when its entity expired without a pickup.</summary>
    private bool DiscardGroundStackLocked(EntityKey groundItem)
    {
        if (!_stacksByGround.TryGetValue(groundItem, out var stack))
        {
            return true;
        }

        return DiscardStackLocked(stack);
    }

    /// <summary>Drops an entry that no longer has any reason to exist.</summary>
    private void PruneEntryLocked(CharacterEntry entry)
    {
        if (entry.Bound
            || !entry.ProjectionConsumed
            || OwnsAnyStackLocked(entry.CharacterId)
            || IsPinnedDropOwnerLocked(entry.Key)
            || HasPendingPairLocked(entry.CharacterId))
        {
            return;
        }

        if (_entriesByKey.TryGetValue(entry.Key, out var byKey) && ReferenceEquals(byKey, entry))
        {
            _entriesByKey.Remove(entry.Key);
        }

        if (_entriesByCharacter.TryGetValue(entry.CharacterId, out var byCharacter)
            && ReferenceEquals(byCharacter, entry))
        {
            _entriesByCharacter.Remove(entry.CharacterId);
        }
    }

    /// <summary>Determines whether a character still owns any ground stack in any phase.</summary>
    private bool OwnsAnyStackLocked(Guid characterId) =>
        _stacksByOwner.TryGetValue(characterId, out var stacks) && stacks.Count > 0;

    /// <summary>Determines whether an entity key owns a staged drop that cannot commit without its entry.</summary>
    private bool IsPinnedDropOwnerLocked(EntityKey key) => _pinnedDropOwners.Contains(key);

    /// <summary>Determines whether a character is named by a not-yet-stored joint save.</summary>
    private bool HasPendingPairLocked(Guid characterId)
    {
        foreach (var pending in _pendingPairs.Values)
        {
            if (pending.FirstId == characterId || pending.SecondId == characterId)
            {
                return true;
            }
        }

        return false;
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

    /// <summary>Reads the played total of a character clock at one authoritative tick.</summary>
    private static long PlayedAt(PlayedClock? clock, long tick, long fallback) =>
        clock is { } value ? value.TotalTicks + Math.Max(0, tick - value.SavedAtTick) : fallback;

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

        lock (_stateGate)
        {
            if (Volatile.Read(ref _sealed) != 0
                || !TryApplyTrade(entry, entry.ParticipantA, entry.InventoryA, entry.EquipmentA, out var first)
                || !TryApplyTrade(entry, entry.ParticipantB, entry.InventoryB, entry.EquipmentB, out var second))
            {
                return false;
            }

            var json = string.Create(
                CultureInfo.InvariantCulture,
                $$"""{"trade":"{{entry.Trade}}","tick":{{entry.Tick.Value}},"characters":["{{first.Id}}","{{second.Id}}"]}""");
            var changeId = DeterministicChangeId(TradeChangeDomain, entry.Trade.Value, entry.Tick.Value);

            _pendingPairs[changeId] = new PendingPair(
                changeId,
                entry.Trade,
                entry.ParticipantA,
                entry.ParticipantB,
                first.Id,
                second.Id,
                PendingPairState.Staged,
                _tick.Value,
                _tick.Value);

            if (!_stagingZone.IsEmpty)
            {
                _stagedTrades.Add(new StagedTrade(entry, first, second, json));
                return true;
            }

            return CommitTradeLocked(in entry, first, second, json);
        }
    }

    /// <summary>Hands one validated trade to the worker and updates the entries only on acceptance.</summary>
    private bool CommitTradeLocked(
        in TradeJournalEntry entry,
        CharacterRecord first,
        CharacterRecord second,
        string json)
    {
        var changeId = DeterministicChangeId(TradeChangeDomain, entry.Trade.Value, entry.Tick.Value);

        if (!_entriesByKey.TryGetValue(entry.ParticipantA, out var firstEntry)
            || !_entriesByKey.TryGetValue(entry.ParticipantB, out var secondEntry))
        {
            RemoveStagedPendingPairLocked(changeId);
            _metrics?.Rejected();
            return false;
        }

        if (!TryOverlayStacksCore(first, GetOwnerStacksLocked(first.Id), excluded: null, out var firstDurable, logFailure: true)
            || !TryOverlayStacksCore(second, GetOwnerStacksLocked(second.Id), excluded: null, out var secondDurable, logFailure: true))
        {
            _metrics?.Rejected();
            RemoveStagedPendingPairLocked(changeId);
            return false;
        }

        if (Volatile.Read(ref _sealed) != 0
            || !_worker.TryEnqueueJointSave(firstDurable, secondDurable, "trade.committed", json, changeId))
        {
            _metrics?.Rejected();
            RemoveStagedPendingPairLocked(changeId);
            return false;
        }

        // Worker accepted: only now apply entries, clocks, ticks, and the pending pair.
        _queue.Discard(first.Id);
        _queue.Discard(second.Id);
        firstEntry.Raw = first;
        firstEntry.RawTick = entry.Tick.Value;
        firstEntry.ProjectionConsumed = false;
        secondEntry.Raw = second;
        secondEntry.RawTick = entry.Tick.Value;
        secondEntry.ProjectionConsumed = false;
        MarkPlayedLocked(firstEntry, first.State.PlayedTicks, entry.Tick.Value);
        MarkPlayedLocked(secondEntry, second.State.PlayedTicks, entry.Tick.Value);

        if (_pendingPairs.TryGetValue(changeId, out var pending))
        {
            pending.State = PendingPairState.Enqueued;
            pending.EnqueuedTick = _tick.Value;
            pending.LastLoggedTick = _tick.Value;
        }
        else
        {
            _pendingPairs[changeId] = new PendingPair(
                changeId,
                entry.Trade,
                entry.ParticipantA,
                entry.ParticipantB,
                first.Id,
                second.Id,
                PendingPairState.Enqueued,
                _tick.Value,
                _tick.Value);
        }

        firstEntry.Revision++;
        secondEntry.Revision++;
        ConsumeRemovedStacksLocked(firstEntry.CharacterId);
        ConsumeRemovedStacksLocked(secondEntry.CharacterId);
        return true;
    }

    /// <summary>Reports whether a trade has reached durable storage.</summary>
    /// <param name="trade">The trade identity.</param>
    /// <returns><see langword="true"/> once the worker no longer holds the pair.</returns>
    public bool IsStored(TradeId trade)
    {
        lock (_stateGate)
        {
            foreach (var pending in _pendingPairs.Values)
            {
                if (pending.TradeId is { } pendingTrade && pendingTrade.Equals(trade))
                {
                    return false;
                }
            }

            return true;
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

        lock (_stateGate)
        {
            _stagedSnapshots.Clear();
            _stagedTrades.Clear();
            _stagedCustody.Clear();
            _pinnedDropOwners.Clear();
        }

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

        if (_stagedTrades.Count == 0 && _stagedCustody.Count == 0)
        {
            return;
        }

        lock (_stateGate)
        {
            var zone = _stagingZone;
            var simulatedGround = new Dictionary<EntityKey, GroundStack>(_stacksByGround);
            var simulatedOwners = new Dictionary<Guid, List<GroundStack>>(_stacksByOwner.Count);
            foreach (var owner in _stacksByOwner)
            {
                simulatedOwners[owner.Key] = [.. owner.Value];
            }

            var simulatedRaws = new Dictionary<Guid, CharacterRecord>();
            var pairPickups = 0;

            for (var index = 0; index < _stagedCustody.Count; index++)
            {
                var staged = _stagedCustody[index];
                if (staged.Kind == CustodyKind.Drop)
                {
                    var drop = staged.Drop;
                    if (!_entriesByKey.TryGetValue(drop.Owner, out var owner))
                    {
                        throw CommitRefusal(
                            $"The staged drop of ground item {drop.GroundItem} in zone {zone} names an owner without a durable binding and cannot be committed.");
                    }

                    if (drop.MaxStack <= 0 || simulatedGround.ContainsKey(drop.GroundItem))
                    {
                        throw CommitRefusal(
                            $"The staged drop of ground item {drop.GroundItem} in zone {zone} is invalid and cannot be committed.");
                    }

                    var baseRaw = SimulatedRaw(owner, simulatedRaws);
                    var newRaw = BuildInventoryRecord(
                        baseRaw,
                        owner.Played,
                        drop.OwnerInventory,
                        drop.OwnerEquipment,
                        drop.Tick.Value);
                    simulatedRaws[owner.CharacterId] = newRaw;
                    var stack = new GroundStack(
                        drop.Zone,
                        drop.GroundItem,
                        drop.Owner,
                        owner.CharacterId,
                        drop.Slot,
                        drop.Item,
                        drop.Amount,
                        drop.MaxStack,
                        drop.Tick.Value,
                        GroundStackPhase.OnGround);
                    simulatedGround[drop.GroundItem] = stack;
                    SimulatedOwnerStacks(simulatedOwners, owner.CharacterId).Add(stack);

                    if (!TryOverlayStacksCore(
                            newRaw,
                            SimulatedOwnerStacksIfAny(simulatedOwners, owner.CharacterId),
                            excluded: null,
                            out _,
                            logFailure: false))
                    {
                        throw CommitRefusal(
                            $"The staged drop of ground item {drop.GroundItem} in zone {zone} cannot overlay its owner's custody stacks and cannot be committed.");
                    }

                    continue;
                }

                if (staged.Kind == CustodyKind.Pickup)
                {
                    var pickup = staged.Pickup;
                    if (!_entriesByKey.TryGetValue(pickup.Actor, out var actor))
                    {
                        throw CommitRefusal(
                            $"The staged pickup of ground item {staged.GroundItem} in zone {zone} names a picker without a durable binding and cannot be committed.");
                    }

                    simulatedGround.TryGetValue(pickup.GroundItem, out var stack);
                    if (stack is not null && stack.Phase != GroundStackPhase.OnGround)
                    {
                        throw CommitRefusal(
                            $"The staged pickup of ground item {pickup.GroundItem} in zone {zone} targets a stack that is no longer on the ground and cannot be committed.");
                    }

                    var actorRaw = SimulatedRaw(actor, simulatedRaws);
                    if (stack is null)
                    {
                        var updated = BuildInventoryRecord(
                            actorRaw,
                            actor.Played,
                            pickup.ActorInventory,
                            pickup.ActorEquipment,
                            pickup.Tick.Value);
                        if (!TryOverlayStacksCore(
                                updated,
                                SimulatedOwnerStacksIfAny(simulatedOwners, actor.CharacterId),
                                excluded: null,
                                out _,
                                logFailure: false))
                        {
                            throw CommitRefusal(
                                $"The staged pickup of ground item {pickup.GroundItem} in zone {zone} cannot overlay the picker's custody stacks and cannot be committed.");
                        }

                        simulatedRaws[actor.CharacterId] = updated;
                        continue;
                    }

                    if (!_entriesByCharacter.TryGetValue(stack.OwnerCharacterId, out var owner))
                    {
                        _logger.LogError(
                            "The ground stack {GroundItem} owned by character {CharacterId} has no custody entry; the staged pickup was refused as an invariant violation.",
                            pickup.GroundItem,
                            stack.OwnerCharacterId);
                        throw CommitRefusal(
                            $"The staged pickup of ground item {pickup.GroundItem} in zone {zone} names an owner without a custody entry and cannot be committed.");
                    }

                    if (actor.CharacterId == owner.CharacterId)
                    {
                        var updated = BuildInventoryRecord(
                            actorRaw,
                            actor.Played,
                            pickup.ActorInventory,
                            pickup.ActorEquipment,
                            pickup.Tick.Value);
                        RemoveSimulatedStack(simulatedGround, simulatedOwners, stack);
                        if (!TryOverlayStacksCore(
                                updated,
                                SimulatedOwnerStacksIfAny(simulatedOwners, actor.CharacterId),
                                excluded: null,
                                out _,
                                logFailure: false))
                        {
                            throw CommitRefusal(
                                $"The staged pickup of ground item {pickup.GroundItem} in zone {zone} cannot overlay the picker's custody stacks and cannot be committed.");
                        }

                        simulatedRaws[actor.CharacterId] = updated;
                        continue;
                    }

                    var ownerRaw = SimulatedRaw(owner, simulatedRaws);
                    if (pickup.HasOwnerState
                        && (pickup.Owner.Equals(stack.OwnerKey) || pickup.Owner.Equals(owner.Key)))
                    {
                        ownerRaw = BuildInventoryRecord(
                            ownerRaw,
                            owner.Played,
                            pickup.OwnerInventory,
                            pickup.OwnerEquipment,
                            pickup.Tick.Value);
                    }
                    else
                    {
                        ownerRaw = AdvancePlayedRecord(ownerRaw, owner.Played, pickup.Tick.Value);
                    }

                    var actorUpdated = BuildInventoryRecord(
                        actorRaw,
                        actor.Played,
                        pickup.ActorInventory,
                        pickup.ActorEquipment,
                        pickup.Tick.Value);

                    if (!TryOverlayStacksCore(
                            ownerRaw,
                            SimulatedOwnerStacksIfAny(simulatedOwners, owner.CharacterId),
                            excluded: stack,
                            out _,
                            logFailure: false)
                        || !TryOverlayStacksCore(
                            actorUpdated,
                            SimulatedOwnerStacksIfAny(simulatedOwners, actor.CharacterId),
                            excluded: null,
                            out _,
                            logFailure: false))
                    {
                        throw CommitRefusal(
                            $"The staged pickup of ground item {pickup.GroundItem} in zone {zone} cannot overlay both characters and cannot be committed.");
                    }

                    RemoveSimulatedStack(simulatedGround, simulatedOwners, stack);
                    simulatedRaws[owner.CharacterId] = ownerRaw;
                    simulatedRaws[actor.CharacterId] = actorUpdated;
                    pairPickups++;
                    continue;
                }

                if (simulatedGround.TryGetValue(staged.GroundItem, out var discarded)
                    && discarded.Phase == GroundStackPhase.OnGround)
                {
                    RemoveSimulatedStack(simulatedGround, simulatedOwners, discarded);
                }
            }

            for (var index = 0; index < _stagedTrades.Count; index++)
            {
                var trade = _stagedTrades[index];
                if (trade.First.Id == trade.Second.Id)
                {
                    throw CommitRefusal(
                        $"The staged trade {trade.Entry.Trade} of zone {zone} names character {trade.First.Id} on both sides and cannot be committed.");
                }

                if (!_entriesByKey.ContainsKey(trade.Entry.ParticipantA)
                    || !_entriesByKey.ContainsKey(trade.Entry.ParticipantB))
                {
                    throw CommitRefusal(
                        $"The staged trade {trade.Entry.Trade} of zone {zone} names a participant without a durable binding and cannot be committed.");
                }

                if (!TryOverlayStacksCore(
                        trade.First,
                        SimulatedOwnerStacksIfAny(simulatedOwners, trade.First.Id),
                        excluded: null,
                        out _,
                        logFailure: false)
                    || !TryOverlayStacksCore(
                        trade.Second,
                        SimulatedOwnerStacksIfAny(simulatedOwners, trade.Second.Id),
                        excluded: null,
                        out _,
                        logFailure: false))
                {
                    throw CommitRefusal(
                        $"The staged trade {trade.Entry.Trade} of zone {zone} cannot overlay its participants' custody stacks and cannot be committed.");
                }
            }

            var pairs = _stagedTrades.Count + pairPickups;
            if (pairs > 0 && !_worker.CanEnqueueTrades(pairs))
            {
                throw CommitRefusal(
                    $"The persistence worker cannot accept {pairs} staged pair save(s) from zone {zone}; the tick is refused before any durable effect is applied.");
            }
        }
    }

    /// <summary>Reads the simulated raw record of one entry during preflight.</summary>
    private static CharacterRecord SimulatedRaw(CharacterEntry entry, Dictionary<Guid, CharacterRecord> raws) =>
        raws.TryGetValue(entry.CharacterId, out var raw) ? raw : entry.Raw;

    /// <summary>Returns or creates the simulated owned-stack list of one character.</summary>
    private static List<GroundStack> SimulatedOwnerStacks(
        Dictionary<Guid, List<GroundStack>> owners,
        Guid characterId)
    {
        if (!owners.TryGetValue(characterId, out var stacks))
        {
            stacks = [];
            owners[characterId] = stacks;
        }

        return stacks;
    }

    /// <summary>Returns the simulated owned-stack list of one character, or <see langword="null"/>.</summary>
    private static List<GroundStack>? SimulatedOwnerStacksIfAny(
        Dictionary<Guid, List<GroundStack>> owners,
        Guid characterId) =>
        owners.TryGetValue(characterId, out var stacks) && stacks.Count > 0 ? stacks : null;

    /// <summary>Removes a simulated stack from the preflight copies.</summary>
    private static void RemoveSimulatedStack(
        Dictionary<EntityKey, GroundStack> ground,
        Dictionary<Guid, List<GroundStack>> owners,
        GroundStack stack)
    {
        if (ground.TryGetValue(stack.GroundKey, out var current) && ReferenceEquals(current, stack))
        {
            ground.Remove(stack.GroundKey);
        }

        if (owners.TryGetValue(stack.OwnerCharacterId, out var stacks))
        {
            stacks.Remove(stack);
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
                        committed = CommitPickupLocked(in pickup);
                    }
                    else
                    {
                        committed = DiscardGroundStackLocked(staged.GroundItem);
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
                bool committed;
                lock (_stateGate)
                {
                    committed = CommitTradeLocked(in entry, trade.First, trade.Second, trade.Json);
                }

                if (!committed)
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
            lock (_stateGate)
            {
                _pinnedDropOwners.Clear();
            }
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
        lock (_stateGate)
        {
            // Scan the pending-pair ledger itself: CommitZoneEffects clears the staged lists in its finally
            // before the pipeline calls this, so a staged trade left uncommitted by an earlier refusal would
            // otherwise keep HasPendingSave stuck forever.
            _pendingPairScratch.Clear();
            foreach (var pair in _pendingPairs)
            {
                if (pair.Value.State == PendingPairState.Staged)
                {
                    _pendingPairScratch.Add(pair.Key);
                }
            }

            for (var index = 0; index < _pendingPairScratch.Count; index++)
            {
                _pendingPairs.Remove(_pendingPairScratch[index]);
            }

            _pendingPairScratch.Clear();
            _pinnedDropOwners.Clear();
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

    /// <summary>Removes a staged pending pair when its trade is refused before acceptance.</summary>
    private void RemoveStagedPendingPairLocked(Guid changeId)
    {
        if (_pendingPairs.TryGetValue(changeId, out var pending)
            && pending.State == PendingPairState.Staged)
        {
            _pendingPairs.Remove(changeId);
        }
    }

    /// <summary>Builds a trade participant's raw record from the staged result and its current raw state.</summary>
    private bool TryApplyTrade(
        in TradeJournalEntry entry,
        EntityKey key,
        InventoryState inventory,
        EquipmentState? equipment,
        out CharacterRecord record)
    {
        if (!_entriesByKey.TryGetValue(key, out var entryState))
        {
            record = null!;
            return false;
        }

        record = BuildInventoryRecordLocked(
            entryState,
            entryState.Raw,
            inventory,
            equipment,
            entry.Tick.Value);
        return true;
    }

    /// <summary>Advances the played-time clock of a participant after its durable state was accepted.</summary>
    private void MarkPlayedLocked(CharacterEntry entry, long totalTicks, long tick)
    {
        if (entry.Bound || entry.Played is not null)
        {
            entry.Played = new PlayedClock(totalTicks, tick);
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

        UpdatePendingPairs(tick);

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


    /// <summary>
    /// Queues the current snapshots of active characters and waits for the persistence worker to write them,
    /// without sealing the persistence boundary.
    /// </summary>
    /// <param name="snapshots">The active character snapshots to save.</param>
    /// <param name="timeout">The flush deadline.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The requested, rejected and still-pending counts.</returns>
    /// <remarks>
    /// This is the administrative save-all path. Unlike <see cref="FlushAsync"/>, it leaves the boundary
    /// open so the server keeps running: snapshots are queued at disconnect priority, handed to the worker,
    /// and the call waits until the worker reports no pending write for each character or the deadline
    /// expires.
    /// </remarks>
    public async Task<CharacterSaveAllResult> SaveAllAsync(
        IReadOnlyCollection<Characters.CharacterSnapshot> snapshots,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        var ids = new HashSet<Guid>();
        var requested = 0;
        var rejected = 0;

        foreach (var snapshot in snapshots)
        {
            requested++;
            if (!RequestSaveAll(snapshot))
            {
                rejected++;
                continue;
            }

            ids.Add(snapshot.CharacterId);
        }

        if (ids.Count == 0)
        {
            return new CharacterSaveAllResult(requested, rejected, 0, Flushed: rejected == 0);
        }

        lock (_handoverGate)
        {
            DrainQueueIntoWorker();
        }

        var deadline = _timeProvider.GetUtcNow() + (timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pending = 0;
            foreach (var id in ids)
            {
                if (_queue.Contains(id) || _worker.HasPending(id))
                {
                    pending++;
                }
            }

            if (pending == 0)
            {
                return new CharacterSaveAllResult(requested, rejected, 0, Flushed: rejected == 0);
            }

            if (_timeProvider.GetUtcNow() >= deadline)
            {
                return new CharacterSaveAllResult(requested, rejected, pending, Flushed: false);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10), _timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Marks stored pairs done and logs a pair that stays unstored past the threshold.</summary>
    private void UpdatePendingPairs(Tick tick)
    {
        if (_pendingPairs.Count == 0)
        {
            return;
        }

        lock (_stateGate)
        {
            _pendingPairScratch.Clear();

            foreach (var pair in _pendingPairs)
            {
                var changeId = pair.Key;
                var pending = pair.Value;
                if (pending.State != PendingPairState.Enqueued)
                {
                    continue;
                }

                if (!_worker.IsJointSavePending(changeId))
                {
                    _pendingPairScratch.Add(changeId);
                    continue;
                }

                var elapsed = tick.Value - pending.EnqueuedTick;
                if (elapsed >= _stuckTradeTicks && tick.Value - pending.LastLoggedTick >= _stuckTradeTicks)
                {
                    pending.LastLoggedTick = tick.Value;
                    if (pending.TradeId is { } trade)
                    {
                        _logger.LogError(
                            "The joint save of trade {TradeId} for characters {FirstCharacterId} and {SecondCharacterId} has not been stored after {ElapsedTicks} ticks (threshold {ThresholdTicks}); the trade completion stays withheld while the pair is retried.",
                            trade,
                            pending.FirstId,
                            pending.SecondId,
                            elapsed,
                            _stuckTradeTicks);
                    }
                    else
                    {
                        _logger.LogError(
                            "The joint save of item pickup change {ChangeId} for characters {FirstCharacterId} and {SecondCharacterId} has not been stored after {ElapsedTicks} ticks (threshold {ThresholdTicks}); the pair is retried while both claims wait.",
                            changeId,
                            pending.FirstId,
                            pending.SecondId,
                            elapsed,
                            _stuckTradeTicks);
                    }
                }
            }

            for (var index = 0; index < _pendingPairScratch.Count; index++)
            {
                var changeId = _pendingPairScratch[index];
                if (_pendingPairs.Remove(changeId, out var removed))
                {
                    PruneByIdLocked(removed.FirstId);
                    PruneByIdLocked(removed.SecondId);
                }
            }

            _pendingPairScratch.Clear();
        }
    }

    /// <summary>Prunes the entry of one character when it has no reason to remain.</summary>
    private void PruneByIdLocked(Guid characterId)
    {
        if (_entriesByCharacter.TryGetValue(characterId, out var entry))
        {
            PruneEntryLocked(entry);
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

    /// <summary>One character while bound, projected, owning custody, or having a pending pair.</summary>
    internal sealed class CharacterEntry(Guid characterId, EntityKey key)
    {
        /// <summary>The durable character identity.</summary>
        internal Guid CharacterId { get; } = characterId;

        /// <summary>The current entity key bound to this entry.</summary>
        internal EntityKey Key { get; set; } = key;

        /// <summary>The latest raw durable record; never contains an owned custody stack.</summary>
        internal CharacterRecord Raw { get; set; } = null!;

        /// <summary>The authoritative tick the raw record was captured at.</summary>
        internal long RawTick { get; set; }

        /// <summary>Whether the character is currently in a world.</summary>
        internal bool Bound { get; set; }

        /// <summary>Bumped on every custody-affecting or retained-state mutation.</summary>
        internal long Revision { get; set; }

        /// <summary>The running played-time total, or <see langword="null"/> when no longer accruing.</summary>
        internal PlayedClock? Played { get; set; }

        /// <summary>Whether a drain already consumed the retained projection.</summary>
        internal bool ProjectionConsumed { get; set; }
    }

    /// <summary>One dropped ground stack held as custody of its owner.</summary>
    private sealed class GroundStack(
        ZoneId zone,
        EntityKey groundKey,
        EntityKey ownerKey,
        Guid ownerCharacterId,
        int slot,
        ContentId<ItemDefinition> item,
        int amount,
        int maxStack,
        long dropTick,
        GroundStackPhase phase)
    {
        /// <summary>The zone that owns the dropped ground entity.</summary>
        public ZoneId Zone { get; } = zone;

        /// <summary>The durable key of the ground entity.</summary>
        public EntityKey GroundKey { get; } = groundKey;

        /// <summary>The durable identity of the owner at drop time.</summary>
        public EntityKey OwnerKey { get; } = ownerKey;

        /// <summary>The durable character identity of the owner.</summary>
        public Guid OwnerCharacterId { get; } = ownerCharacterId;

        /// <summary>The inventory slot the stack came from.</summary>
        public int Slot { get; } = slot;

        /// <summary>The dropped item.</summary>
        public ContentId<ItemDefinition> Item { get; } = item;

        /// <summary>The dropped amount.</summary>
        public int Amount { get; } = amount;

        /// <summary>The item's positive stack cap at the drop.</summary>
        public int MaxStack { get; } = maxStack;

        /// <summary>The authoritative tick of the drop.</summary>
        public long DropTick { get; } = dropTick;

        /// <summary>The custody phase of the stack.</summary>
        public GroundStackPhase Phase { get; set; } = phase;
    }

    /// <summary>Whether a ground stack is live, released with its zone, or expired with a removal marker.</summary>
    private enum GroundStackPhase
    {
        /// <summary>The stack is still live on the ground and can be picked up.</summary>
        OnGround = 0,

        /// <summary>The stack was released with its zone and only remains as a durable overlay.</summary>
        Released = 1,

        /// <summary>The stack expired on the ground and stays as a marker until a load or save removes it.</summary>
        Removed = 2,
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

    /// <summary>The state of a joint save in the pending-pair ledger.</summary>
    private enum PendingPairState
    {
        /// <summary>The pair was recorded for a staged zone tick and not yet handed to the worker.</summary>
        Staged = 0,

        /// <summary>The worker accepted the pair and has not reported it stored yet.</summary>
        Enqueued = 1,
    }

    /// <summary>One joint save in the ledger, covering a trade or a pickup between two characters.</summary>
    private sealed class PendingPair(
        Guid changeId,
        TradeId? tradeId,
        EntityKey firstKey,
        EntityKey secondKey,
        Guid firstId,
        Guid secondId,
        PendingPairState state,
        long enqueuedTick,
        long lastLoggedTick)
    {
        /// <summary>The identity of the outbox change record this pair is written with.</summary>
        public Guid ChangeId { get; } = changeId;

        /// <summary>The trade identity, or <see langword="null"/> for an item pickup pair.</summary>
        public TradeId? TradeId { get; } = tradeId;

        /// <summary>The durable identity of the first participant.</summary>
        public EntityKey FirstKey { get; } = firstKey;

        /// <summary>The durable identity of the second participant.</summary>
        public EntityKey SecondKey { get; } = secondKey;

        /// <summary>The durable identity of the first stored character.</summary>
        public Guid FirstId { get; } = firstId;

        /// <summary>The durable identity of the second stored character.</summary>
        public Guid SecondId { get; } = secondId;

        /// <summary>Whether the pair is staged for a zone tick or already accepted by the worker.</summary>
        public PendingPairState State { get; set; } = state;

        /// <summary>The tick the pair was enqueued at.</summary>
        public long EnqueuedTick { get; set; } = enqueuedTick;

        /// <summary>The last tick a stuck-pair log was written.</summary>
        public long LastLoggedTick { get; set; } = lastLoggedTick;
    }

    /// <summary>The authoritative played-time total of a character through one tick.</summary>
    /// <param name="TotalTicks">The total played ticks already recorded for the character.</param>
    /// <param name="SavedAtTick">The authoritative tick the total is current through.</param>
    internal readonly record struct PlayedClock(long TotalTicks, long SavedAtTick);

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
