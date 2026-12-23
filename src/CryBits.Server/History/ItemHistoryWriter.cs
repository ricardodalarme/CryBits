using System.Collections.Immutable;
using CryBits.Core.History;
using CryBits.Persistence.Models;
using CryBits.Server.Persistence;
using CryBits.Simulation.Domain.History;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.History;

/// <summary>
/// Writes the queued item and money history facts to the durable ledger off the tick.
/// </summary>
/// <remarks>
/// <para>
/// Each fact becomes one append-only row. Consecutive small changes of the same character, item, kind,
/// reason and other side within <see cref="CoalesceTicks"/> are joined into one row so a burst of tiny
/// moves does not flood the ledger. The writer follows an item lot with a trace identity: a creation gets
/// a new trace, a move carries the source lot's trace to the other side, and a destruction closes with the
/// last trace.
/// </para>
/// <para>
/// A failed append is retried and never dropped; the queue is drained only after the batch is stored. On
/// shutdown the writer drains what is left before it stops. Nothing here runs on the simulation tick.
/// </para>
/// </remarks>
public sealed class ItemHistoryWriter : IHostedService, IAsyncDisposable
{
    /// <summary>The default number of authoritative ticks across which tiny changes are joined.</summary>
    public const int DefaultCoalesceTicks = 30;

    /// <summary>
    /// The mask that maps a 64-bit trade identity onto the positive 63-bit ledger reference.
    /// </summary>
    /// <remarks>
    /// The ledger stores its trade reference in a signed 64-bit column with a non-negative check, while
    /// <see cref="CryBits.Simulation.Domain.Trade.TradeId"/> is an unsigned 64-bit counter seeded from a
    /// hash. Clamping the high values to <c>long.MaxValue</c> made every such trade share one reference, so
    /// undo-trade could hit several trades at once. Clearing the top bit is stable and keeps distinct trade
    /// identities distinct, with zero reserved for entries that are not trades.
    /// </remarks>
    public const ulong ReferenceMask = long.MaxValue;

    private const int BatchSize = 1000;

    private readonly ServerItemHistoryJournal _journal;
    private readonly IPersistenceStoreFactory _stores;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ItemHistoryWriter> _logger;
    private readonly Lock _stateGate = new();
    private readonly Dictionary<(Guid Character, Guid Item), Guid> _latestTrace = [];
    private readonly Dictionary<TransferKey, Guid> _pendingTransfers = [];
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _loop;
    private bool _seeded;

    /// <summary>Creates the writer.</summary>
    /// <param name="journal">The queue the simulation writes to.</param>
    /// <param name="stores">The persistence scope factory.</param>
    /// <param name="timeProvider">The clock for entry timestamps, or <see langword="null"/> for the system clock.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="coalesceTicks">How many ticks apart two small identical changes may be and still join.</param>
    public ItemHistoryWriter(
        ServerItemHistoryJournal journal,
        IPersistenceStoreFactory stores,
        TimeProvider? timeProvider = null,
        ILogger<ItemHistoryWriter>? logger = null,
        int coalesceTicks = DefaultCoalesceTicks)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _stores = stores ?? throw new ArgumentNullException(nameof(stores));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ItemHistoryWriter>.Instance;
        CoalesceTicks = Math.Max(0, coalesceTicks);
    }

    /// <summary>The number of ticks across which tiny identical changes are joined.</summary>
    public int CoalesceTicks { get; }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await SeedAsync(cancellationToken).ConfigureAwait(false);
        _loop = RunAsync(_lifetime.Token);
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try
            {
                await _loop.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Shutdown ran out of time; the final flush still runs below.
            }
        }

        try
        {
            await DrainOnceAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "The item history writer could not flush on shutdown.");
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }

    /// <summary>Seeds the trace tracker from the existing ledger once.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A task that completes when the ledger has been replayed.</returns>
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        lock (_stateGate)
        {
            if (_seeded)
            {
                return;
            }
        }

        var scope = await _stores.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        await using (scope.ConfigureAwait(false))
        {
            var existing = await scope.History.ListAllAsync(null, null, cancellationToken).ConfigureAwait(false);
            if (existing.IsFailure)
            {
                _logger.LogWarning(
                    "The item history trace tracker could not read the ledger ({Code}: {Message}); new traces start fresh.",
                    existing.Error.Code,
                    existing.Error.Message);
            }
            else
            {
                lock (_stateGate)
                {
                    foreach (var row in existing.Value)
                    {
                        _latestTrace[(row.CharacterId, row.ItemId)] = row.TraceId;
                    }

                    _seeded = true;
                }
            }
        }
    }

    /// <summary>Drains one batch of queued facts, links traces, joins small changes and appends the rows.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How many rows were appended.</returns>
    public async Task<int> DrainOnceAsync(CancellationToken cancellationToken = default)
    {
        await SeedAsync(cancellationToken).ConfigureAwait(false);

        var facts = new List<ItemHistoryFact>(BatchSize);
        if (_journal.Drain(facts, BatchSize) == 0)
        {
            return 0;
        }

        var now = _timeProvider.GetUtcNow();
        var rows = new List<ItemHistoryRecord>(facts.Count);
        lock (_stateGate)
        {
            foreach (var fact in facts)
            {
                AppendFactRowLocked(fact, now, rows);
            }
        }

        if (rows.Count == 0)
        {
            return 0;
        }

        var batch = rows.ToImmutableArray();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var scope = await _stores.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var appended = await scope.History.AppendBatchAsync(batch, cancellationToken).ConfigureAwait(false);
                if (appended.IsSuccess)
                {
                    return batch.Length;
                }

                _logger.LogError(
                    "Appending {Count} item history row(s) failed with {Code}: {Message}; retrying.",
                    batch.Length,
                    appended.Error.Code,
                    appended.Error.Message);
            }
            finally
            {
                await scope.DisposeAsync().ConfigureAwait(false);
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), _timeProvider, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The rows stay queued in memory for the flush; they are not dropped on cancellation here.
                throw;
            }
        }
    }

    private void AppendFactRowLocked(ItemHistoryFact fact, DateTimeOffset now, List<ItemHistoryRecord> rows)
    {
        if (fact.Character.IsEmpty || fact.Item.IsEmpty || fact.Amount <= 0)
        {
            return;
        }

        var character = fact.Character.Value;
        var item = fact.Item.Value;
        var other = fact.Other.IsEmpty ? (Guid?)null : fact.Other.Value;
        var ground = fact.GroundKey.IsEmpty ? Guid.Empty : fact.GroundKey.Value;
        var reference = TradeReferenceOf(fact.Reference);

        Guid trace;
        switch (fact.Kind)
        {
            case ItemHistoryKind.Created:
                trace = Guid.CreateVersion7();
                break;

            case ItemHistoryKind.Destroyed:
                trace = _latestTrace.TryGetValue((character, item), out var known) ? known : Guid.CreateVersion7();
                break;

            default:
                trace = ResolveMovedTraceLocked(fact, ref reference, character, item, other, ground);
                break;
        }

        _latestTrace[(character, item)] = trace;

        var row = new ItemHistoryRecord(
            Guid.CreateVersion7(),
            trace,
            now,
            fact.Tick.Value,
            fact.Kind,
            fact.Reason,
            fact.IsMoney,
            character,
            other,
            item,
            fact.Amount,
            fact.Before,
            fact.After,
            reference,
            ground == Guid.Empty ? null : ground);

        if (rows.Count > 0 && CanJoin(rows[^1], row, out var joined))
        {
            rows[^1] = joined;
            return;
        }

        rows.Add(row);
    }

    /// <summary>Maps a trade identity onto its stable non-negative ledger reference.</summary>
    /// <param name="identity">The trade identity.</param>
    /// <returns>A positive reference, or zero when the fact is not a trade.</returns>
    public static long TradeReferenceOf(ulong identity)
    {
        if (identity == 0)
        {
            return 0;
        }

        var mapped = (long)(identity & ReferenceMask);
        return mapped == 0 ? long.MaxValue : mapped;
    }

    private Guid ResolveMovedTraceLocked(
        in ItemHistoryFact fact,
        ref long reference,
        Guid character,
        Guid item,
        Guid? other,
        Guid ground)
    {
        if (other is { } source)
        {
            var incomingKey = new TransferKey(reference, ground, item, source);
            if (_pendingTransfers.Remove(incomingKey, out var incomingTrace))
            {
                return incomingTrace;
            }
        }

        var trace = _latestTrace.TryGetValue((character, item), out var known) ? known : Guid.CreateVersion7();
        _pendingTransfers[new TransferKey(reference, ground, item, character)] = trace;
        return trace;
    }

    private bool CanJoin(ItemHistoryRecord last, ItemHistoryRecord row, out ItemHistoryRecord joined)
    {
        joined = last;
        if (last.CharacterId != row.CharacterId
            || last.ItemId != row.ItemId
            || last.Kind != row.Kind
            || last.Reason != row.Reason
            || last.IsMoney != row.IsMoney
            || last.OtherCharacterId != row.OtherCharacterId
            || last.GroundKey != row.GroundKey
            || last.Reference != row.Reference
            || last.TraceId != row.TraceId
            || (last.After > last.Before) != (row.After > row.Before))
        {
            return false;
        }

        var difference = row.Tick - last.Tick;
        if (difference < 0 || difference > CoalesceTicks)
        {
            return false;
        }

        joined = last with
        {
            Amount = last.Amount + row.Amount,
            After = row.After,
            Tick = row.Tick,
            OccurredAt = row.OccurredAt,
        };
        return true;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var written = await DrainOnceAsync(cancellationToken).ConfigureAwait(false);
                if (written == 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), _timeProvider, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping the server cancels the loop; StopAsync flushes what is left.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "The item history writer loop stopped unexpectedly.");
        }
    }

    private readonly record struct TransferKey(long Reference, Guid GroundKey, Guid ItemId, Guid Source);
}
