using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.Records;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Saving;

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
/// A batch stays with the writer until it is stored, so a failed or cancelled append is retried. On shutdown
/// the writer stores everything left, within the time the host allows. Nothing here runs on the simulation tick.
/// </para>
/// </remarks>
public sealed class ItemHistoryWriter : IHostedService, IAsyncDisposable
{
    /// <summary>The default number of authoritative ticks across which tiny changes are joined.</summary>
    public const int DefaultCoalesceTicks = TickRate.DefaultHertz;

    private const int BatchSize = 1000;

    private readonly ServerItemHistoryJournal _journal;
    private readonly IPersistenceStoreFactory _stores;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ItemHistoryWriter> _logger;
    private readonly Lock _stateGate = new();
    private readonly Dictionary<(Guid Character, Guid Item), Guid> _latestTrace = [];
    private readonly Dictionary<TransferKey, Guid> _pendingTransfers = [];
    private readonly Dictionary<TransferKey, Guid> _priorTradeTraces = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly byte[] _run = RandomNumberGenerator.GetBytes(16);

    private ImmutableArray<ItemHistoryRecord> _unstored = [];
    private Task? _loop;
    private long _lastTradeReference;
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
        int coalesceTicks = DefaultCoalesceTicks
    )
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _stores = stores ?? throw new ArgumentNullException(nameof(stores));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ItemHistoryWriter>.Instance;
        CoalesceTicks = Math.Max(0, coalesceTicks);
        _journal.TraceResolver = AssignTrace;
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
            while (await DrainOnceAsync(cancellationToken).ConfigureAwait(false) > 0) { }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(
                exception,
                "The item history writer could not flush on shutdown; {Count} change(s) are not in the ledger.",
                _unstored.Length + _journal.Count
            );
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
            var existing = await scope.History.GetLatestTracesAsync(cancellationToken).ConfigureAwait(false);
            if (existing.IsFailure)
            {
                _logger.LogWarning(
                    "The item history trace tracker could not read the ledger ({Code}: {Message}); new traces start fresh.",
                    existing.Error.Code,
                    existing.Error.Message
                );
            }
            else
            {
                lock (_stateGate)
                {
                    foreach (var (key, traceId) in existing.Value)
                    {
                        _latestTrace.TryAdd(key, traceId);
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

        if (_unstored.IsEmpty)
        {
            _unstored = TakeRows();
        }

        var batch = _unstored;
        if (batch.IsEmpty)
        {
            return 0;
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var scope = await _stores.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // Not cancellable: an append abandoned after its commit would be written a second time.
                var appended = await scope
                    .History.AppendBatchAsync(batch, CancellationToken.None)
                    .ConfigureAwait(false);
                if (appended.IsSuccess)
                {
                    _unstored = [];
                    return batch.Length;
                }

                _logger.LogError(
                    "Appending {Count} item history row(s) failed with {Code}: {Message}; retrying.",
                    batch.Length,
                    appended.Error.Code,
                    appended.Error.Message
                );
            }
            finally
            {
                await scope.DisposeAsync().ConfigureAwait(false);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), _timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    private static ItemHistoryFact Fact(
        in BankChange change,
        ItemChangeKind kind,
        ContentId<ItemDefinition> item,
        long quantity,
        long before,
        long after,
        bool isMoney
    ) =>
        new(
            kind,
            ItemHistoryReasons.Bank,
            change.Character,
            default,
            item,
            (int)quantity,
            (int)before,
            (int)after,
            isMoney,
            change.Tick,
            0,
            default
        );

    /// <summary>
    /// The history of one bank change, for the transaction that stores it: what left or entered the bag was
    /// moved, or destroyed when it paid for something.
    /// </summary>
    /// <param name="change">The change.</param>
    public ImmutableArray<ItemHistoryRecord> BuildBankRows(in BankChange change)
    {
        var facts = ImmutableArray.CreateBuilder<ItemHistoryFact>();
        var seen = new HashSet<ContentId<ItemDefinition>>();
        var before = change.Before;
        var after = change.Inventory;
        for (var index = 0; index < InventoryState.Capacity * 2; index++)
        {
            var stack =
                index < InventoryState.Capacity
                    ? before.GetSlot(index)
                    : after.GetSlot(index - InventoryState.Capacity);
            if (stack.IsEmpty || !seen.Add(stack.Item))
            {
                continue;
            }

            var was = ItemHistoryFacts.Total(before, stack.Item);
            var now = ItemHistoryFacts.Total(after, stack.Item);
            var isMoney = stack.Item.Equals(change.Currency);
            var spent = isMoney ? change.Spent : 0;
            var moved = Math.Abs(now - was) - spent;
            if (moved > 0)
            {
                facts.Add(Fact(change, ItemChangeKind.Moved, stack.Item, moved, was, now + spent, isMoney));
            }

            if (spent > 0)
            {
                facts.Add(Fact(change, ItemChangeKind.Destroyed, stack.Item, spent, now + spent, now, isMoney));
            }
        }

        return BuildTradeRows(facts.ToImmutable());
    }

    /// <summary>Turns the history of one trade into ledger rows, for the caller to store with the trade.</summary>
    /// <param name="facts">The trade's facts.</param>
    /// <returns>The rows. This writer does not append them.</returns>
    /// <remarks>
    /// Memory only and O(facts), so the tick thread may call it without draining queued off-tick history.
    /// </remarks>
    public ImmutableArray<ItemHistoryRecord> BuildTradeRows(ImmutableArray<ItemHistoryFact> facts)
    {
        if (facts.IsDefaultOrEmpty)
        {
            return [];
        }

        var rows = new List<ItemHistoryRecord>(facts.Length);
        lock (_stateGate)
        {
            AppendFactsLocked(facts, _timeProvider.GetUtcNow(), rows);
        }

        return [.. rows];
    }

    private ImmutableArray<ItemHistoryRecord> TakeRows()
    {
        var traced = new List<ServerItemHistoryJournal.TracedFact>();
        if (_journal.DrainTraced(traced, BatchSize) == 0)
        {
            return [];
        }

        var now = _timeProvider.GetUtcNow();
        var rows = new List<ItemHistoryRecord>(traced.Count);
        var hasUntraced = false;
        for (var index = 0; index < traced.Count; index++)
        {
            if (traced[index].TraceId is null)
            {
                hasUntraced = true;
                break;
            }
        }

        if (!hasUntraced)
        {
            for (var index = 0; index < traced.Count; index++)
            {
                AppendPreTracedRow(traced[index].Fact, traced[index].TraceId!.Value, now, rows);
            }

            return [.. rows];
        }

        lock (_stateGate)
        {
            for (var index = 0; index < traced.Count; index++)
            {
                var entry = traced[index];
                if (entry.TraceId is { } traceId)
                {
                    AppendPreTracedRow(entry.Fact, traceId, now, rows);
                }
                else
                {
                    var resolved = AssignTraceLocked(entry.Fact);
                    AppendPreTracedRow(entry.Fact, resolved, now, rows);
                }
            }
        }

        return [.. rows];
    }

    private Guid AssignTrace(ItemHistoryFact fact)
    {
        lock (_stateGate)
        {
            return AssignTraceLocked(fact);
        }
    }

    private Guid AssignTraceLocked(in ItemHistoryFact fact)
    {
        var character = fact.Character.Value;
        var item = fact.Item.Value;
        var other = fact.Other.IsEmpty ? (Guid?)null : fact.Other.Value;
        var ground = fact.GroundKey.IsEmpty ? Guid.Empty : fact.GroundKey.Value;
        var reference = TradeReferenceOf(fact.Reference);

        if (fact.Kind == ItemChangeKind.Created)
        {
            var created = Guid.CreateVersion7();
            _latestTrace[(character, item)] = created;
            return created;
        }

        if (fact.Kind == ItemChangeKind.Destroyed)
        {
            var destroyed = _latestTrace.TryGetValue((character, item), out var known) ? known : Guid.CreateVersion7();
            _latestTrace[(character, item)] = destroyed;
            return destroyed;
        }

        var incoming = fact.After > fact.Before;
        var outgoing = fact.After < fact.Before;

        if (incoming && other is { } source)
        {
            var incomingKey = new TransferKey(reference, ground, item, source);
            if (_pendingTransfers.Remove(incomingKey, out var incomingTrace))
            {
                if (
                    reference != 0
                    && _latestTrace.TryGetValue((character, item), out var prior)
                    && prior != incomingTrace
                )
                {
                    if (reference != _lastTradeReference || _priorTradeTraces.Count >= 64)
                    {
                        _priorTradeTraces.Clear();
                        _lastTradeReference = reference;
                    }

                    _priorTradeTraces[new TransferKey(reference, ground, item, character)] = prior;
                }

                _latestTrace[(character, item)] = incomingTrace;
                return incomingTrace;
            }
        }

        var outgoingKey = new TransferKey(reference, ground, item, character);
        Guid trace;
        var keptPrior = false;
        if (outgoing && reference != 0 && _priorTradeTraces.Remove(outgoingKey, out var priorTrace))
        {
            trace = priorTrace;
            keptPrior = true;
        }
        else
        {
            trace = _latestTrace.TryGetValue((character, item), out var known) ? known : Guid.CreateVersion7();
        }

        if (!keptPrior)
        {
            _latestTrace[(character, item)] = trace;
        }

        if (outgoing && (other is not null || ground != Guid.Empty))
        {
            _pendingTransfers[outgoingKey] = trace;
        }

        return trace;
    }

    private void AppendPreTracedRow(
        in ItemHistoryFact fact,
        Guid trace,
        DateTimeOffset now,
        List<ItemHistoryRecord> rows
    )
    {
        if (fact.Character.IsEmpty || fact.Item.IsEmpty || fact.Amount <= 0)
        {
            return;
        }

        var reference = TradeReferenceOf(fact.Reference);
        var ground = fact.GroundKey.IsEmpty ? (Guid?)null : fact.GroundKey.Value;
        var row = new ItemHistoryRecord(
            Guid.CreateVersion7(),
            trace,
            now,
            fact.Tick.Value,
            ToLedgerKind(fact.Kind),
            fact.Reason,
            fact.IsMoney,
            fact.Character.Value,
            fact.Other.IsEmpty ? null : fact.Other.Value,
            fact.Item.Value,
            fact.Amount,
            fact.Before,
            fact.After,
            reference,
            ground
        );

        if (rows.Count > 0 && CanJoin(rows[^1], row, out var joined))
        {
            rows[^1] = joined;
            return;
        }

        rows.Add(row);
    }

    private void AppendFactsLocked(
        IReadOnlyList<ItemHistoryFact> facts,
        DateTimeOffset now,
        List<ItemHistoryRecord> rows
    )
    {
        HashSet<TransferKey>? outgoingKeys = null;
        for (var index = 0; index < facts.Count; index++)
        {
            var fact = facts[index];
            if (
                fact.Kind is ItemChangeKind.Created or ItemChangeKind.Destroyed
                || fact.Character.IsEmpty
                || fact.Item.IsEmpty
                || fact.Amount <= 0
                || fact.After >= fact.Before
            )
            {
                continue;
            }

            var other = fact.Other.IsEmpty ? (Guid?)null : fact.Other.Value;
            var ground = fact.GroundKey.IsEmpty ? Guid.Empty : fact.GroundKey.Value;
            if (other is null && ground == Guid.Empty)
            {
                continue;
            }

            outgoingKeys ??= [];
            outgoingKeys.Add(
                new TransferKey(TradeReferenceOf(fact.Reference), ground, fact.Item.Value, fact.Character.Value)
            );
        }

        Dictionary<TransferKey, Guid>? priorTraces = null;
        for (var index = 0; index < facts.Count; index++)
        {
            var fact = facts[index];
            if (
                outgoingKeys is not null
                && fact.Kind is not (ItemChangeKind.Created or ItemChangeKind.Destroyed)
                && !fact.Character.IsEmpty
                && !fact.Item.IsEmpty
                && fact.Amount > 0
                && fact.After > fact.Before
            )
            {
                var character = fact.Character.Value;
                var item = fact.Item.Value;
                var ground = fact.GroundKey.IsEmpty ? Guid.Empty : fact.GroundKey.Value;
                var key = new TransferKey(TradeReferenceOf(fact.Reference), ground, item, character);
                if (outgoingKeys.Contains(key) && _latestTrace.TryGetValue((character, item), out var prior))
                {
                    priorTraces ??= [];
                    priorTraces.TryAdd(key, prior);
                }
            }

            AppendFactRowLocked(fact, now, rows, priorTraces);
        }
    }

    private void AppendFactRowLocked(
        ItemHistoryFact fact,
        DateTimeOffset now,
        List<ItemHistoryRecord> rows,
        Dictionary<TransferKey, Guid>? priorTraces
    )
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
        var keptPrior = false;
        switch (fact.Kind)
        {
            case ItemChangeKind.Created:
                trace = Guid.CreateVersion7();
                break;

            case ItemChangeKind.Destroyed:
                trace = _latestTrace.TryGetValue((character, item), out var known) ? known : Guid.CreateVersion7();
                break;

            default:
                trace = ResolveMovedTraceLocked(
                    fact,
                    reference,
                    character,
                    item,
                    other,
                    ground,
                    priorTraces,
                    out keptPrior
                );
                break;
        }

        if (!keptPrior)
        {
            _latestTrace[(character, item)] = trace;
        }

        var row = new ItemHistoryRecord(
            Guid.CreateVersion7(),
            trace,
            now,
            fact.Tick.Value,
            ToLedgerKind(fact.Kind),
            fact.Reason,
            fact.IsMoney,
            character,
            other,
            item,
            fact.Amount,
            fact.Before,
            fact.After,
            reference,
            ground == Guid.Empty ? null : ground
        );

        if (rows.Count > 0 && CanJoin(rows[^1], row, out var joined))
        {
            rows[^1] = joined;
            return;
        }

        rows.Add(row);
    }

    /// <summary>Maps a trade identity of this run of the server onto its ledger reference.</summary>
    /// <param name="identity">The trade identity.</param>
    /// <returns>A positive reference, or zero when the fact is not a trade.</returns>
    /// <remarks>
    /// Trade identities are a deterministic count, so they repeat after every restart. The reference mixes in
    /// a random value of this process, so undoing one trade never reaches a trade of another run.
    /// </remarks>
    public long TradeReferenceOf(ulong identity)
    {
        if (identity == 0)
        {
            return 0;
        }

        Span<byte> input = stackalloc byte[24];
        _run.CopyTo(input);
        BinaryPrimitives.WriteUInt64LittleEndian(input[16..], identity);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);

        // The ledger column is signed and non-negative, and zero means "not a trade".
        return Math.Max(1, BinaryPrimitives.ReadInt64LittleEndian(hash) & long.MaxValue);
    }

    private Guid ResolveMovedTraceLocked(
        in ItemHistoryFact fact,
        long reference,
        Guid character,
        Guid item,
        Guid? other,
        Guid ground,
        Dictionary<TransferKey, Guid>? priorTraces,
        out bool keptPrior
    )
    {
        keptPrior = false;
        var incoming = fact.After > fact.Before;
        var outgoing = fact.After < fact.Before;
        if (incoming && other is { } source)
        {
            var incomingKey = new TransferKey(reference, ground, item, source);
            if (_pendingTransfers.Remove(incomingKey, out var incomingTrace))
            {
                return incomingTrace;
            }
        }

        var outgoingKey = new TransferKey(reference, ground, item, character);
        Guid trace;
        if (outgoing && priorTraces is not null && priorTraces.TryGetValue(outgoingKey, out var prior))
        {
            // The same character gave and received this item in one trade; the outgoing row keeps the
            // lot it gave, while the incoming lot stays the latest trace.
            trace = prior;
            keptPrior = true;
        }
        else
        {
            trace = _latestTrace.TryGetValue((character, item), out var known) ? known : Guid.CreateVersion7();
        }

        if (outgoing && (other is not null || ground != Guid.Empty))
        {
            _pendingTransfers[outgoingKey] = trace;
        }

        return trace;
    }

    private bool CanJoin(ItemHistoryRecord last, ItemHistoryRecord row, out ItemHistoryRecord joined)
    {
        joined = last;
        if (
            last.CharacterId != row.CharacterId
            || last.ItemId != row.ItemId
            || last.Kind != row.Kind
            || last.Reason != row.Reason
            || last.IsMoney != row.IsMoney
            || last.OtherCharacterId != row.OtherCharacterId
            || last.GroundKey != row.GroundKey
            || last.Reference != row.Reference
            || last.TraceId != row.TraceId
            || (last.After > last.Before) != (row.After > row.Before)
        )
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
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var written = await DrainOnceAsync(cancellationToken).ConfigureAwait(false);
                if (written == 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), _timeProvider, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Stopping the server cancels the loop; StopAsync flushes what is left.
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogError(exception, "Writing the item history failed; retrying.");
                await Task.Delay(TimeSpan.FromSeconds(1), _timeProvider, cancellationToken)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private static ItemHistoryKind ToLedgerKind(ItemChangeKind kind) =>
        kind switch
        {
            ItemChangeKind.Created => ItemHistoryKind.Created,
            ItemChangeKind.Moved => ItemHistoryKind.Moved,
            ItemChangeKind.Destroyed => ItemHistoryKind.Destroyed,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    private readonly record struct TransferKey(long Reference, Guid GroundKey, Guid ItemId, Guid Source);
}
