using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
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

    /// <summary>The maximum number of characters with a pending snapshot.</summary>
    public int Capacity { get; init; } = DefaultCapacity;

    /// <summary>How long a dirty snapshot is coalesced, in seconds.</summary>
    public int DebounceSeconds { get; init; } = DefaultDebounceSeconds;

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
/// </remarks>
public sealed class TickCharacterPersistence : ICharacterSnapshotSink, IPersistenceTickStep
{
    private readonly ICharacterPersistenceWorker _worker;
    private readonly CharacterSaveQueue _queue;
    private readonly TimeProvider _timeProvider;
    private readonly PersistenceMetrics? _metrics;
    private readonly ILogger<TickCharacterPersistence> _logger;
    private readonly Dictionary<EntityKey, CharacterRecord> _bindings = [];
    private readonly CharacterSaveRequest[] _due;

    private Tick _tick;
    private int _degraded;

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
    }

    /// <summary>The pending-save queue.</summary>
    public CharacterSaveQueue Queue => _queue;

    /// <summary>The number of characters whose identity is bound to a durable record.</summary>
    public int BoundCharacterCount => _bindings.Count;

    /// <inheritdoc />
    public bool IsDegraded => Volatile.Read(ref _degraded) != 0;

    /// <summary>Binds a spawned character entity to the durable record its session loaded.</summary>
    /// <param name="key">The stable entity key the spawn produced.</param>
    /// <param name="record">The loaded record.</param>
    /// <exception cref="ArgumentException"><paramref name="key"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Rebinding replaces the record, which is how a reconnect hands the boundary the newer loaded version
    /// after the previous session released the character.
    /// </remarks>
    public void BindCharacter(EntityKey key, CharacterRecord record)
    {
        if (key.IsEmpty)
        {
            throw new ArgumentException("A character binding must name a real entity key.", nameof(key));
        }

        ArgumentNullException.ThrowIfNull(record);
        _bindings[key] = record;
    }

    /// <summary>Releases the binding of a character that left the world.</summary>
    /// <param name="key">The entity key the session bound.</param>
    /// <returns><see langword="true"/> when a binding was released.</returns>
    public bool UnbindCharacter(EntityKey key) => _bindings.Remove(key);

    /// <summary>Queues a disconnect-priority save for a record that is leaving the world.</summary>
    /// <param name="record">The record to write.</param>
    /// <param name="priority">The urgency; a disconnect and a shutdown bypass the debounce window.</param>
    /// <returns><see langword="true"/> when the snapshot is queued.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    public bool RequestSave(CharacterRecord record, CharacterSavePriority priority)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (_queue.TryEnqueue(record, priority, _tick))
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
        if (!_bindings.TryGetValue(snapshot.Key, out var baseline))
        {
            // The character was not bound before the persistence phase ran. Refusing is the only safe
            // answer: a record projected without its identity and version would overwrite a newer row.
            _metrics?.Rejected();
            _logger.LogWarning(
                "A character snapshot for entity {EntityKey} was refused because no durable record is bound to it.",
                snapshot.Key);
            return false;
        }

        var updatedAt = _timeProvider.GetUtcNow();

        if (!CharacterSnapshotProjector.TryProject(baseline, in snapshot, updatedAt, out var record, out var error))
        {
            _metrics?.ProjectionFailed();
            _logger.LogError(
                "The character snapshot of {CharacterId} could not be projected ({Error}); the last durable state is kept.",
                baseline.Id,
                error);
            return false;
        }

        var queued = _queue.TryEnqueue(record, CharacterSavePriority.Dirty, _tick);

        if (!queued)
        {
            _metrics?.Rejected();
            _logger.LogWarning(
                "The character persistence queue refused the dirty save of character {CharacterId}; the snapshot is retried on a later tick.",
                record.Id);
        }

        return queued;
    }

    /// <inheritdoc />
    public PersistencePumpResult Pump(Tick tick)
    {
        _tick = tick;

        var collected = _queue.CollectDue(tick, _due);
        var enqueued = 0;
        var rejected = 0;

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

    /// <summary>Hands every pending snapshot to the worker at shutdown priority.</summary>
    private void DrainQueueIntoWorker()
    {
        while (true)
        {
            var collected = _queue.CollectAll(_due);

            if (collected == 0)
            {
                return;
            }

            var accepted = 0;

            for (var index = 0; index < collected; index++)
            {
                var request = _due[index];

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
}
