using CryBits.Content.Definitions;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Inventory;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Server.History;
using CryBits.Server.Ticking;
using CryBits.Simulation.GroundItems;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Trade;
using Microsoft.Extensions.Logging;
using System.Globalization;
using SimulationSnapshot = CryBits.Simulation.Snapshots.CharacterSnapshot;

namespace CryBits.Server.Persistence;

/// <summary>
/// Decides when a character record goes to the persistence worker: debounce, priority, backpressure,
/// shutdown flush and save-all.
/// </summary>
public sealed class SaveScheduler
{
    private readonly ICharacterPersistenceWorker _worker;

    private readonly TimeProvider _timeProvider;

    private readonly PersistenceMetrics? _metrics;

    private readonly ILogger _logger;

    private readonly CharacterSaveQueue _queue;

    /// <summary>Held while due saves move to the worker, so none is ever in neither place.</summary>
    internal Lock HandoverGate = new();

    private readonly CharacterSaveRequest[] _due;

    private readonly CharacterSaveRequest[] _flushBuffer;

    private readonly Lock _tickGate = new();

    private Tick _tick;

    private int _tickStarted;

    private int _sealed;

    private int _degraded;

    internal SaveScheduler(
        ICharacterPersistenceWorker worker,
        CharacterSaveQueue queue,
        int capacity,
        TimeProvider timeProvider,
        PersistenceMetrics? metrics,
        ILogger logger)
    {
        _worker = worker;
        _queue = queue;
        _due = new CharacterSaveRequest[capacity];
        _flushBuffer = new CharacterSaveRequest[capacity];
        _timeProvider = timeProvider;
        _metrics = metrics;
        _logger = logger;
    }

    /// <summary>The pending-save queue.</summary>
    public CharacterSaveQueue Queue => _queue;

    /// <summary>Whether a flush failed, so durable state may be behind.</summary>
    public bool IsDegraded => Volatile.Read(ref _degraded) != 0;

    /// <summary>Whether a shutdown flush has started, after which nothing more is accepted.</summary>
    public bool IsSealed => Volatile.Read(ref _sealed) != 0;

    /// <summary>Whether a character has a save that is not stored yet.</summary>
    internal bool IsAwaitingStorage(Guid characterId) => _queue.Contains(characterId) || _worker.HasPending(characterId);

    /// <summary>Advances the authoritative tick; never backwards.</summary>
    internal void BeginTick(Tick tick)
    {
        if (Volatile.Read(ref _sealed) != 0)
        {
            return;
        }

        lock (_tickGate)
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

    /// <summary>Hands one raw record to the save queue under the sealed check.</summary>
    internal bool TryEnqueue(CharacterRecord record, CharacterSavePriority priority)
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
    internal PersistencePumpResult Pump(Tick tick)
    {
        if (Volatile.Read(ref _sealed) != 0)
        {
            return new PersistencePumpResult(0, _queue.Count, 0, IsDegraded);
        }

        BeginTick(tick);

        var enqueued = 0;
        var rejected = 0;

        lock (HandoverGate)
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
    /// Hands the queued saves to the worker and waits for those characters without sealing the boundary.
    /// </summary>
    internal async Task<CharacterSaveAllResult> WaitStoredAsync(
        HashSet<Guid> ids,
        int requested,
        int rejected,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        lock (HandoverGate)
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

    /// <summary>Reads the authoritative tick the boundary is at, on any thread.</summary>
    /// <returns>A consistent snapshot of the tick the tick thread last began.</returns>
    /// <remarks>
    /// <see cref="Tick"/> is a value type, so a cross-thread read outside the state gate could observe a torn
    /// value; the drain path resolves played time and debounce origins through here instead.
    /// </remarks>
    internal Tick CurrentTick()
    {
        lock (_tickGate)
        {
            return _tick;
        }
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
}
