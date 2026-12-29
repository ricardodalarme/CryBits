using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Saving;
using CryBits.Persistence.Records;
using CryBits.Server.Metrics;
using CryBits.Server.Saving.Ledgers;
using CryBits.Simulation.Game;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Saving;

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
    public const int DefaultStuckTradeTicks = 15 * TickRate.DefaultHertz;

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
                "The tick rate is not initialized; construct it with a positive hertz value."
            );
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
/// <see cref="CharacterRoster.BindCharacter"/> records the entity key a spawn produced and the record it was loaded from. An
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
/// complete marks the boundary degraded. The host reads <see cref="SaveScheduler.IsDegraded"/> (or its runtime status) to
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
/// pipeline) before it calls <see cref="SaveScheduler.FlushAsync"/>; flushing while a tick is in progress is a host
/// programming error. The boundary enforces the contract instead of trusting it: a flush seals the boundary,
/// so a later <see cref="BeginTick"/>, <see cref="Pump"/>, <see cref="TryEnqueue"/>, or
/// <see cref="RequestSave(CharacterRecord, CharacterSavePriority)"/> is ignored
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
/// <b>Ground items:</b> a drop leaves the dropper's saved inventory at once, so the saved record is always
/// the simulated inventory and no save can be refused because of what lies on the ground. Ground items are
/// not durable: a stack that nobody picked up before a zone teardown or a server stop is gone. A pickup of
/// another character's drop writes both characters as one pair transaction, so a stop cannot leave the
/// stack in both rows.
/// </para>
/// <para>
/// <b>Threading</b> (ADR-055 shutdown order, W7-H review W-1): the tick thread owns projection and custody,
/// but a session drain runs on its own thread and reads and consumes entries and played-time clocks. One
/// gate covers every access. Lock order is <c>_handoverGate -&gt; _stateGate -&gt; queue/worker</c>:
/// the roster gate may be held across a non-blocking queue or worker enqueue so a pair or pickup
/// computes, enqueues, and only then mutates state without a drain observing half of it. It is never held
/// across an await or blocking I/O.
/// </para>
/// </remarks>
public sealed class TickCharacterPersistence
    : ICharacterSaveSink,
        ICharacterSaveRefusalSource,
        IPersistenceTickStep,
        IZoneEffects
{
    private readonly ICharacterPersistenceWorker _worker;

    private readonly TimeProvider _timeProvider;

    private readonly PersistenceMetrics? _metrics;

    private readonly ILogger<TickCharacterPersistence> _logger;

    private readonly IZoneStagedLedger[] _ledgers;

    private readonly List<StagedSnapshot> _stagedSnapshots = [];

    /// <summary>Characters pruned from the roster whose cached worker version can be evicted once queued saves reach the worker.</summary>
    /// <remarks>Guarded by <see cref="CharacterRoster.Gate"/>.</remarks>
    private readonly HashSet<Guid> _pendingVersionEvictions = [];

    /// <summary>
    /// Deferred snapshot refusals, grouped by the zone whose commit refused them. Tick-thread only.
    /// </summary>
    /// <remarks>
    /// A snapshot refusal is reported only to the zone that produced the snapshot, so one zone's snapshot
    /// system can never drain or apply another zone's refusal. Both the commit and the snapshot system run
    /// on the authoritative tick thread, so no gate is needed.
    /// </remarks>
    private readonly Dictionary<ZoneId, Queue<StagedSnapshotRefusal>> _refusedSnapshots = [];

    private ZoneId _stagingZone = ZoneId.Empty;

    /// <summary>Creates the boundary.</summary>
    /// <param name="worker">The debounced persistence worker.</param>
    /// <param name="rate">The fixed tick rate, used to resolve the debounce window.</param>
    /// <param name="options">The tuning, or <see langword="null"/> for the defaults.</param>
    /// <param name="timeProvider">The clock used for write timestamps, or <see langword="null"/> for the system clock.</param>
    /// <param name="metrics">The metrics recorder, or <see langword="null"/> when none is configured.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="history">The history writer, to store a trade's history with the trade, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="worker"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The rate or the options are out of range.</exception>
    public TickCharacterPersistence(
        ICharacterPersistenceWorker worker,
        TickRate rate,
        TickPersistenceOptions? options = null,
        TimeProvider? timeProvider = null,
        PersistenceMetrics? metrics = null,
        ILogger<TickCharacterPersistence>? logger = null,
        ItemHistoryWriter? history = null
    )
    {
        ArgumentNullException.ThrowIfNull(worker);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _metrics = metrics;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<TickCharacterPersistence>.Instance;

        var resolved = options ?? new TickPersistenceOptions();
        var queue = new CharacterSaveQueue(resolved.Capacity, resolved.ResolveDebounceTicks(rate));
        Scheduler = new SaveScheduler(worker, queue, resolved.Capacity, _timeProvider, metrics, _logger);
        Roster = new CharacterRoster(Scheduler, _timeProvider);
        JointSaves = new JointSaves(worker, Roster, Math.Max(resolved.StuckTradeTicks, 1), _logger);
        Ledger = new ItemLedger(worker, Scheduler, Roster, JointSaves, _timeProvider, metrics, _logger);
        Trades = new TradeLedger(worker, Scheduler, Roster, JointSaves, metrics, _logger, history);
        Banks = new BankLedger(worker, Scheduler, Roster, _timeProvider, _logger, history);
        Roster.OnBound = (characterId, accountId) => Banks.ReleasePendingBindLocked(characterId, accountId);
        Roster.OnPruned = (characterId, accountId) =>
        {
            Banks.MarkEvictableLocked(characterId, accountId);
            _pendingVersionEvictions.Add(characterId);
        };
        // Commit order is intentional: bank moves happen first in a tick, ground items move before trades
        // in the global-domain phase, and trades commit last so later writes observe earlier inventory changes.
        _ledgers = [Banks, Ledger, Trades];
        _worker = worker;
    }

    /// <summary>When records reach the worker.</summary>
    public SaveScheduler Scheduler { get; }

    /// <summary>The characters in the world.</summary>
    public CharacterRoster Roster { get; }

    /// <summary>Ground items, pickups and returns.</summary>
    public ItemLedger Ledger { get; }

    /// <summary>Trades.</summary>
    public TradeLedger Trades { get; }

    /// <summary>The saves that write two characters at once.</summary>
    public JointSaves JointSaves { get; }

    /// <summary>What banks hold.</summary>
    public BankLedger Banks { get; }

    /// <summary>Whether a character is still in the world or has a save that is not stored yet.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <returns><see langword="true"/> while loading it could read an older copy.</returns>
    public bool HasPendingSave(Guid characterId)
    {
        lock (Scheduler.HandoverGate)
        {
            lock (Roster.Gate)
            {
                if (Roster.ByCharacter.TryGetValue(characterId, out var entry) && entry.Bound)
                {
                    if (!entry.Lingering)
                    {
                        return true;
                    }

                    // A lingering character is loaded to return to it, never to spawn from the stored copy,
                    // and its fight keeps queueing saves; only a half-written change holds the claim back.
                    return JointSaves.HasPendingPairLocked(characterId);
                }

                if (JointSaves.HasPendingPairLocked(characterId))
                {
                    return true;
                }

                // Lock order is Scheduler.HandoverGate -> Roster.Gate -> queue/worker: both checks are non-blocking.
                return Scheduler.IsAwaitingStorage(characterId);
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
    public bool RequestSave(SessionCharacter snapshot, CharacterSavePriority priority)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // The gate is held across the non-blocking queue enqueue (lock order Roster.Gate -> queue) so a
        // pickup or trade cannot land between reading the raw record and consuming the projection.
        lock (Roster.Gate)
        {
            Roster.ByKey.TryGetValue(snapshot.Key, out var entry);

            // An entry whose drop is still on the ground keeps its raw record as the baseline even after a
            // drain consumed the projection: the selection-time snapshot could still contain the dropped
            // stack and duplicate it.
            var raw =
                entry is not null && (!entry.ProjectionConsumed || Ledger.OwnsAnyStackLocked(entry.CharacterId))
                    ? entry.Raw
                : entry is null ? snapshot.Record
                : PendingReturns.With(snapshot.Record, PendingReturns.Read(entry.Raw));

            if (entry is not null)
            {
                long total;
                if (entry.Played is { } clock)
                {
                    var elapsed = Scheduler.CurrentTick().Value - clock.SavedAtTick;
                    total = elapsed > 0 ? clock.TotalTicks + elapsed : clock.TotalTicks;
                }
                else
                {
                    total = raw.State.PlayedTicks;
                }

                // Played time is monotonic even when the record falls back to a selection snapshot.
                raw = PlayedTime.WithPlayedTicks(raw, Math.Max(total, entry.Raw.State.PlayedTicks));
            }

            if (!Scheduler.TryEnqueue(raw, priority))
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
                entry.Raw = PlayedTime.WithPlayedTicks(entry.Raw, raw.State.PlayedTicks);

                if (entry.Bound)
                {
                    entry.Played = new PlayedClock(raw.State.PlayedTicks, Scheduler.CurrentTick().Value);
                }
                else
                {
                    // The drain is the last save of an unbound character; it stops accruing played time.
                    entry.Played = null;
                }
            }

            if (entry is not null)
            {
                Roster.PruneEntryLocked(entry);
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
    public bool RequestSaveAll(SessionCharacter snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (Roster.Gate)
        {
            Roster.ByKey.TryGetValue(snapshot.Key, out var entry);
            if (entry is null)
            {
                Roster.ByCharacter.TryGetValue(snapshot.CharacterId, out entry);
            }

            var raw = entry?.Raw ?? snapshot.Record;
            if (entry is not null)
            {
                long total;
                if (entry.Played is { } clock)
                {
                    var elapsed = Scheduler.CurrentTick().Value - clock.SavedAtTick;
                    total = elapsed > 0 ? clock.TotalTicks + elapsed : clock.TotalTicks;
                }
                else
                {
                    total = raw.State.PlayedTicks;
                }

                raw = PlayedTime.WithPlayedTicks(raw, Math.Max(total, entry.Raw.State.PlayedTicks));
            }

            // Deliberately do not touch ProjectionConsumed, Raw, or Played: the drain owns consuming the
            // projection, and a checkpoint must be repeatable and leave that state intact.
            return Scheduler.TryEnqueue(raw, CharacterSavePriority.Disconnect);
        }
    }

    /// <summary>Queues a disconnect-priority save for a record that is leaving the world.</summary>
    /// <param name="record">The record to write.</param>
    /// <param name="priority">The urgency; a disconnect and a shutdown bypass the debounce window.</param>
    /// <returns><see langword="true"/> when the snapshot is queued.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    public bool RequestSave(CharacterRecord record, CharacterSavePriority priority)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!Scheduler.TryEnqueue(record, priority))
        {
            return false;
        }

        lock (Roster.Gate)
        {
            Roster.PruneByIdLocked(record.Id);
        }

        return true;
    }

    /// <inheritdoc />
    public bool TryEnqueue(in CharacterSave snapshot)
    {
        if (Scheduler.IsSealed)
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
                    _stagingZone
                );
                return false;
            }

            _stagedSnapshots.Add(new StagedSnapshot(snapshot.Key, snapshot.Handle, snapshot.Zone, tick, record));
            return true;
        }

        return CommitSnapshot(snapshot.Key, tick, record);
    }

    /// <summary>Validates a snapshot and projects it onto the bound raw record.</summary>
    private bool TryProjectSnapshot(in CharacterSave snapshot, out CharacterRecord record, out Tick tick)
    {
        CharacterRecord? baseline = null;
        long playedTicks = 0;
        var moveOnly = false;

        lock (Roster.Gate)
        {
            if (Roster.ByKey.TryGetValue(snapshot.Key, out var entry) && entry.Bound)
            {
                baseline = entry.Raw;
                moveOnly =
                    ReferenceEquals(entry.Projected, baseline)
                    && !snapshot.Position.Map.IsEmpty
                    && snapshot.SameExceptPosition(in entry.ProjectedFrom);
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
                snapshot.Key
            );
            record = null!;
            tick = snapshot.Tick;
            return false;
        }

        var updatedAt = _timeProvider.GetUtcNow();

        // The projection is pure and runs outside the gate, so the tick never holds it over record copying.
        if (moveOnly)
        {
            record = CharacterSaves.Move(baseline, in snapshot, updatedAt, playedTicks);
        }
        else if (!CharacterSaves.TryApply(baseline, in snapshot, updatedAt, playedTicks, out record, out var error))
        {
            _metrics?.ProjectionFailed();
            _logger.LogError(
                "The character snapshot of {CharacterId} could not be projected ({Error}); the last durable state is kept.",
                baseline.Id,
                error
            );
            record = null!;
            tick = snapshot.Tick;
            return false;
        }

        lock (Roster.Gate)
        {
            if (Roster.ByKey.TryGetValue(snapshot.Key, out var entry))
            {
                // Holds only while this very record is what the entry retains: a custody change or a
                // discarded tick leaves another one, and the next snapshot is projected in full.
                entry.Projected = record;
                entry.ProjectedFrom = snapshot;
            }
        }

        tick = snapshot.Tick;
        return true;
    }

    /// <summary>Applies one projected snapshot to the entry and the save queue.</summary>
    private bool CommitSnapshot(EntityKey key, Tick tick, CharacterRecord record)
    {
        Guid characterId;

        lock (Roster.Gate)
        {
            Roster.ByKey.TryGetValue(key, out var entry);
            if (entry is null)
            {
                Roster.ByCharacter.TryGetValue(record.Id, out entry);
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
                    entry.RawTick
                );
                return false;
            }

            if (entry is null)
            {
                entry = new CharacterEntry(record.Id, key);
                Roster.ByKey[key] = entry;
                Roster.ByCharacter[entry.CharacterId] = entry;
            }

            if (entry.Raw is not null)
            {
                // Custody alone owns the pending returns: a projection's baseline may predate a drop or a pickup.
                record = PendingReturns.With(record, PendingReturns.Read(entry.Raw));
            }

            entry.Raw = record;
            entry.RawTick = tick.Value;
            entry.ProjectionConsumed = false;
            entry.Played = new PlayedClock(record.State.PlayedTicks, tick.Value);
        }

        if (!Scheduler.TryEnqueue(record, CharacterSavePriority.Dirty))
        {
            _metrics?.Rejected();
            _logger.LogWarning(
                "The character persistence queue refused the dirty save of character {CharacterId}; the snapshot is retried on a later tick.",
                characterId
            );
            return false;
        }

        lock (Roster.Gate)
        {
            Roster.PruneByIdLocked(characterId);
        }

        return true;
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
        foreach (var ledger in _ledgers)
        {
            ledger.BeginZone(zone);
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

        if (Scheduler.IsSealed)
        {
            throw ItemLedger.CommitRefusal(
                $"The staged effects of zone {_stagingZone} cannot be prepared because the persistence boundary is sealed."
            );
        }

        var hasStaged = false;
        foreach (var ledger in _ledgers)
        {
            if (ledger.HasStaged)
            {
                hasStaged = true;
                break;
            }
        }

        if (!hasStaged)
        {
            return;
        }

        var zone = _stagingZone;
        var pairs = 0;
        foreach (var ledger in _ledgers)
        {
            pairs += ledger.PrepareStaged(zone);
        }

        if (pairs > 0 && !_worker.CanEnqueueTrades(pairs))
        {
            throw ItemLedger.CommitRefusal(
                $"The persistence worker cannot accept {pairs} staged pair save(s) from zone {zone}; the tick is refused before any durable effect is applied."
            );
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
        foreach (var ledger in _ledgers)
        {
            ledger.CloseZone();
        }

        try
        {
            AdoptStagedCustomEquipment();
            foreach (var ledger in _ledgers)
            {
                ledger.CommitStaged(zone);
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
                        snapshot.Zone
                    );
                }
            }
        }
        finally
        {
            _stagedSnapshots.Clear();
            foreach (var ledger in _ledgers)
            {
                ledger.DiscardStaged();
            }
        }
    }

    /// <inheritdoc />
    public void DiscardZoneEffects()
    {
        _stagedSnapshots.Clear();
        _stagingZone = ZoneId.Empty;
        JointSaves.DiscardStaged();
        foreach (var ledger in _ledgers)
        {
            ledger.DiscardStaged();
        }
    }

    /// <summary>
    /// Takes this tick's content-defined equipment for every character a staged custody effect or trade saves.
    /// Those carry only the inventory and the built-in slots, so without it an item unequipped in the same tick
    /// would be saved both in the bag and on the character.
    /// </summary>
    private void AdoptStagedCustomEquipment()
    {
        var saved = new HashSet<EntityKey>();
        foreach (var ledger in _ledgers)
        {
            ledger.AddStagedKeys(saved);
        }

        lock (Roster.Gate)
        {
            foreach (var snapshot in _stagedSnapshots)
            {
                if (saved.Contains(snapshot.Key) && Roster.ByKey.TryGetValue(snapshot.Key, out var entry))
                {
                    entry.Raw = entry.Raw with
                    {
                        State = entry.Raw.State with { CustomEquipment = snapshot.Record.State.CustomEquipment },
                    };
                }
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

        var refusal = queue.Dequeue();
        if (queue.Count == 0)
        {
            _refusedSnapshots.Remove(zone);
        }

        key = refusal.Key;
        handle = refusal.Handle;
        return true;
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

    /// <inheritdoc />
    public PersistencePumpResult Pump(Tick tick)
    {
        if (Scheduler.IsSealed)
        {
            return new PersistencePumpResult(0, Scheduler.Queue.Count, 0, Scheduler.IsDegraded);
        }

        var result = Scheduler.Pump(tick);
        JointSaves.Update(tick);
        Banks.EvictPending();
        EvictPendingVersions();
        return result;
    }

    private void EvictPendingVersions()
    {
        lock (Scheduler.HandoverGate)
            lock (Roster.Gate)
            {
                if (_pendingVersionEvictions.Count == 0)
                {
                    return;
                }

                List<Guid>? resolved = null;
                foreach (var characterId in _pendingVersionEvictions)
                {
                    if (Roster.ByCharacter.ContainsKey(characterId))
                    {
                        resolved ??= [];
                        resolved.Add(characterId);
                        continue;
                    }

                    // Keep the cached version until the final disconnect snapshot has moved from the server
                    // queue into the worker; forgetting earlier would save the disconnect snapshot with its
                    // stale session version and conflict.
                    if (Scheduler.Queue.Contains(characterId))
                    {
                        continue;
                    }

                    _worker.Forget(characterId);
                    resolved ??= [];
                    resolved.Add(characterId);
                }

                if (resolved is not null)
                {
                    foreach (var characterId in resolved)
                    {
                        _pendingVersionEvictions.Remove(characterId);
                    }
                }
            }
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
    /// This is the administrative save-all path. Unlike <see cref="SaveScheduler.FlushAsync"/>, it leaves the boundary
    /// open so the server keeps running: snapshots are queued at disconnect priority, handed to the worker,
    /// and the call waits until the worker reports no pending write for each character or the deadline
    /// expires.
    /// </remarks>
    public async Task<CharacterSaveAllResult> SaveAllAsync(
        IReadOnlyCollection<SessionCharacter> snapshots,
        TimeSpan timeout,
        CancellationToken cancellationToken = default
    )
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

        return await Scheduler
            .WaitStoredAsync(ids, requested, rejected, timeout, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public bool IsDegraded => Scheduler.IsDegraded;

    /// <inheritdoc />
    public void BeginTick(Tick tick) => Scheduler.BeginTick(tick);

    /// <summary>A projected character snapshot waiting for its zone tick to commit.</summary>
    private readonly record struct StagedSnapshot(
        EntityKey Key,
        EntityHandle Handle,
        ZoneId Zone,
        Tick Tick,
        CharacterRecord Record
    );

    /// <summary>A staged snapshot whose commit was refused and must be retried by its zone's snapshot system.</summary>
    private readonly record struct StagedSnapshotRefusal(EntityKey Key, EntityHandle Handle);
}
