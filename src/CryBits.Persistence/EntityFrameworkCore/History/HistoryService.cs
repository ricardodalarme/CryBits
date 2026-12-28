using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Mapping;
using CryBits.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.History;

/// <summary>
/// Reads the item and money history and applies administrator repairs to characters.
/// </summary>
/// <remarks>
/// A repair loads the character rows, changes the inventory slots, updates the rows, appends the history
/// entries and records an administrative audit row in one transaction. It must be run while the server is
/// stopped or the characters are offline, because a running session holds its own copy and would overwrite
/// a row changed behind it. Nothing here runs on the simulation tick. The provider is chosen through
/// <see cref="PersistenceProvider"/>.
/// </remarks>
public sealed class HistoryService
{
    private const byte HostRole = 3;
    private const string ServerIsRunning = "The server is using this database. Stop it, then run the repair again.";
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the service.</summary>
    /// <param name="timeProvider">The clock for timestamps, or <see langword="null"/> for the system clock.</param>
    public HistoryService(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Follows one trace, one entry or one item definition through the ledger.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="key">A trace identity, an entry identity, or an item definition identity.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The timeline, or a stable failure.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public async Task<Result<HistoryTimeline>> FollowAsync(
        string connectionString,
        PersistenceProvider provider,
        string key,
        CancellationToken cancellationToken = default
    )
    {
        if (!Guid.TryParse(key, out var id) || id == Guid.Empty)
        {
            return Result<HistoryTimeline>.Fail(
                HistoryErrors.InvalidRequestError("Give a trace id, an entry id, or an item id as a GUID.")
            );
        }

        await using var store = EfPersistenceStore.Create(provider, connectionString);
        var byTrace = await store.History.ListByTraceAsync(id, cancellationToken).ConfigureAwait(false);
        if (byTrace.IsFailure)
        {
            return Result<HistoryTimeline>.Fail(HistoryErrors.PersistenceFailedError(byTrace.Error.Message));
        }

        if (byTrace.Value.Length > 0)
        {
            var traceNames = await NamesForAsync(store, byTrace.Value, cancellationToken).ConfigureAwait(false);
            return Result<HistoryTimeline>.Ok(new HistoryTimeline(key, "trace", byTrace.Value, traceNames));
        }

        var all = await store.History.ListAllAsync(null, null, cancellationToken).ConfigureAwait(false);
        if (all.IsFailure)
        {
            return Result<HistoryTimeline>.Fail(HistoryErrors.PersistenceFailedError(all.Error.Message));
        }

        foreach (var row in all.Value)
        {
            if (row.Id == id)
            {
                var trace = await store.History.ListByTraceAsync(row.TraceId, cancellationToken).ConfigureAwait(false);
                if (trace.IsFailure)
                {
                    return Result<HistoryTimeline>.Fail(HistoryErrors.PersistenceFailedError(trace.Error.Message));
                }

                var entryNames = await NamesForAsync(store, trace.Value, cancellationToken).ConfigureAwait(false);
                return Result<HistoryTimeline>.Ok(new HistoryTimeline(key, "entry", trace.Value, entryNames));
            }
        }

        var byItem = await store.History.ListByItemAsync(id, 200, cancellationToken).ConfigureAwait(false);
        if (byItem.IsFailure)
        {
            return Result<HistoryTimeline>.Fail(HistoryErrors.PersistenceFailedError(byItem.Error.Message));
        }

        if (byItem.Value.Length == 0)
        {
            return Result<HistoryTimeline>.Fail(
                HistoryErrors.NotFoundError($"No trace, entry or item matches '{key}'.")
            );
        }

        var itemNames = await NamesForAsync(store, byItem.Value, cancellationToken).ConfigureAwait(false);
        return Result<HistoryTimeline>.Ok(new HistoryTimeline(key, "item", byItem.Value, itemNames));
    }
#pragma warning restore CA1822

    /// <summary>Returns one character's ledger day and totals.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="character">The character identity or display name.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The day report, or a stable failure.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public async Task<Result<CharacterDayReport>> CharacterDayAsync(
        string connectionString,
        PersistenceProvider provider,
        string character,
        DateOnly day,
        CancellationToken cancellationToken = default
    )
    {
        await using var store = EfPersistenceStore.Create(provider, connectionString);
        var resolved = await ResolveCharacterAsync(store, character, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<CharacterDayReport>.Fail(resolved.Error);
        }

        var (from, to) = DayRange(day);
        var entries = await store
            .History.ListByCharacterAsync(resolved.Value.Id, from, to, cancellationToken)
            .ConfigureAwait(false);
        if (entries.IsFailure)
        {
            return Result<CharacterDayReport>.Fail(HistoryErrors.PersistenceFailedError(entries.Error.Message));
        }

        long itemsGained = 0;
        long itemsLost = 0;
        long moneyGained = 0;
        long moneyLost = 0;
        foreach (var row in entries.Value)
        {
            if (row.Kind == ItemHistoryKind.Created)
            {
                if (row.IsMoney)
                {
                    moneyGained += row.Amount;
                }
                else
                {
                    itemsGained += row.Amount;
                }
            }
            else if (row.Kind == ItemHistoryKind.Destroyed)
            {
                if (row.IsMoney)
                {
                    moneyLost += row.Amount;
                }
                else
                {
                    itemsLost += row.Amount;
                }
            }
            else if (row.Before > row.After)
            {
                if (row.IsMoney)
                {
                    moneyLost += row.Amount;
                }
                else
                {
                    itemsLost += row.Amount;
                }
            }
            else if (row.After > row.Before)
            {
                if (row.IsMoney)
                {
                    moneyGained += row.Amount;
                }
                else
                {
                    itemsGained += row.Amount;
                }
            }
        }

        var dayNames = await NamesForAsync(store, entries.Value, cancellationToken).ConfigureAwait(false);
        return Result<CharacterDayReport>.Ok(
            new CharacterDayReport(
                resolved.Value.Id,
                resolved.Value.Name,
                day,
                entries.Value,
                itemsGained,
                itemsLost,
                moneyGained,
                moneyLost,
                dayNames
            )
        );
    }
#pragma warning restore CA1822

    /// <summary>Builds the daily report: money by reason, richest characters and alerts.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="thresholds">The alert limits, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The report, or a stable failure.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public async Task<Result<HistoryDailyReport>> DailyReportAsync(
        string connectionString,
        PersistenceProvider provider,
        DateOnly day,
        HistoryAlertThresholds? thresholds = null,
        CancellationToken cancellationToken = default
    )
    {
        var limits = thresholds ?? new HistoryAlertThresholds();
        await using var store = EfPersistenceStore.Create(provider, connectionString);
        var all = await store.History.ListAllAsync(null, null, cancellationToken).ConfigureAwait(false);
        if (all.IsFailure)
        {
            return Result<HistoryDailyReport>.Fail(HistoryErrors.PersistenceFailedError(all.Error.Message));
        }

        var rows = all.Value;
        var names = await LoadCharacterNamesAsync(store, cancellationToken).ConfigureAwait(false);
        var dayStart = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var dayEnd = dayStart.AddDays(1);

        var made = new long[Enum.GetValues<ItemHistoryReason>().Length];
        var spent = new long[made.Length];
        var richest = new Dictionary<Guid, long>();
        var alerts = new List<HistoryAlert>();
        var createdTraces = new Dictionary<Guid, int>();
        var sameAccountTransfers = new Dictionary<(Guid Account, Guid Low, Guid High, bool Forward), long>();
        long dayMoneyTotal = 0;

        foreach (var row in rows)
        {
            if (row.IsMoney)
            {
                richest[row.CharacterId] = row.After;
                if (row.Kind is ItemHistoryKind.Created or ItemHistoryKind.Destroyed)
                {
                    if (row.Amount >= limits.SuddenJumpAmount)
                    {
                        alerts.Add(
                            new HistoryAlert(
                                "money.large_change",
                                $"Character {NameOf(names, row.CharacterId)} changed {row.ItemId:D} by {row.Amount.ToString(CultureInfo.InvariantCulture)} at tick {row.Tick.ToString(CultureInfo.InvariantCulture)}."
                            )
                        );
                    }
                }
            }

            if (row.Kind == ItemHistoryKind.Created && row.Reason != ItemHistoryReason.Admin)
            {
                var count = createdTraces.GetValueOrDefault(row.TraceId) + 1;
                createdTraces[row.TraceId] = count;
            }

            if (row.OccurredAt >= dayStart && row.OccurredAt < dayEnd)
            {
                if (row.IsMoney && (row.Kind == ItemHistoryKind.Created || row.Kind == ItemHistoryKind.Destroyed))
                {
                    var reason = (int)row.Reason;
                    if (row.Kind == ItemHistoryKind.Created)
                    {
                        made[reason] += row.Amount;
                    }
                    else
                    {
                        spent[reason] += row.Amount;
                    }

                    dayMoneyTotal += row.Amount;
                }
            }

            if (
                row.IsMoney
                && row.Reason == ItemHistoryReason.Trade
                && row.Kind == ItemHistoryKind.Moved
                && row.OtherCharacterId is { } other
                && row.Before > row.After
            )
            {
                var fromAccount = AccountOf(names, row.CharacterId);
                var toAccount = AccountOf(names, other);
                if (fromAccount is { } account && account == toAccount)
                {
                    var low = row.CharacterId.CompareTo(other) < 0 ? row.CharacterId : other;
                    var high = row.CharacterId.CompareTo(other) < 0 ? other : row.CharacterId;
                    var forward = row.CharacterId == low;
                    var key = (account, low, high, forward);
                    sameAccountTransfers[key] = sameAccountTransfers.GetValueOrDefault(key) + row.Amount;
                }
            }
        }

        if (dayMoneyTotal >= limits.DailyMoneyVolume)
        {
            alerts.Add(
                new HistoryAlert(
                    "money.daily_volume",
                    $"Money made or spent on {day:yyyy-MM-dd} reached {dayMoneyTotal.ToString(CultureInfo.InvariantCulture)}."
                )
            );
        }

        foreach (
            var pair in sameAccountTransfers
                .Where(pair => pair.Key.Forward)
                .Select(forward =>
                    (
                        Forward: forward,
                        Reverse: sameAccountTransfers.GetValueOrDefault(
                            (forward.Key.Account, forward.Key.Low, forward.Key.High, false)
                        )
                    )
                )
        )
        {
            if (pair.Forward.Value >= limits.OneWayTransferMinimum && pair.Reverse == 0)
            {
                alerts.Add(
                    new HistoryAlert(
                        "money.one_way_same_account",
                        $"Accounts of the same person moved {pair.Forward.Value.ToString(CultureInfo.InvariantCulture)} one way between characters {pair.Forward.Key.Low:D} and {pair.Forward.Key.High:D}."
                    )
                );
            }
        }

        foreach (
            var pair in sameAccountTransfers.Where(pair =>
                !pair.Key.Forward && pair.Value >= limits.OneWayTransferMinimum
            )
        )
        {
            if (sameAccountTransfers.GetValueOrDefault((pair.Key.Account, pair.Key.Low, pair.Key.High, true)) == 0)
            {
                alerts.Add(
                    new HistoryAlert(
                        "money.one_way_same_account",
                        $"Accounts of the same person moved {pair.Value.ToString(CultureInfo.InvariantCulture)} one way between characters {pair.Key.Low:D} and {pair.Key.High:D}."
                    )
                );
            }
        }

        foreach (var pair in createdTraces.Where(pair => pair.Value > 1))
        {
            alerts.Add(
                new HistoryAlert(
                    "item.duplicate_trace",
                    $"Trace {pair.Key:D} was created {pair.Value.ToString(CultureInfo.InvariantCulture)} times; the same unique id appears twice."
                )
            );
        }

        var moneyByReason = new List<MoneyReasonTotal>();
        foreach (var reason in Enum.GetValues<ItemHistoryReason>())
        {
            var index = (int)reason;
            if (made[index] != 0 || spent[index] != 0)
            {
                moneyByReason.Add(new MoneyReasonTotal(reason, made[index], spent[index]));
            }
        }

        var richestList = richest
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key)
            .Take(20)
            .Select(pair => new RichestCharacter(pair.Key, NameOf(names, pair.Key), pair.Value))
            .ToImmutableArray();

        return Result<HistoryDailyReport>.Ok(new HistoryDailyReport(day, [.. moneyByReason], richestList, [.. alerts]));
    }
#pragma warning restore CA1822

    /// <summary>Gives items or money to a character as an administrator repair.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="character">The character identity or display name.</param>
    /// <param name="itemId">The item definition identity.</param>
    /// <param name="amount">The positive amount to give.</param>
    /// <param name="isMoney">Whether the item is the game's currency.</param>
    /// <param name="requester">Who requested the repair, for the audit row.</param>
    /// <param name="maxStack">The most one inventory slot may hold of the item: one when it does not stack.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What changed, or a stable failure after which nothing changed.</returns>
    public Task<Result<ItemRepairResult>> GiveAsync(
        string connectionString,
        PersistenceProvider provider,
        string character,
        Guid itemId,
        int amount,
        bool isMoney,
        string requester,
        int maxStack,
        CancellationToken cancellationToken = default
    ) =>
        RepairItemAsync(
            connectionString,
            provider,
            character,
            itemId,
            amount,
            isMoney,
            requester,
            give: true,
            maxStack,
            cancellationToken
        );

    /// <summary>Takes items or money away from a character as an administrator repair.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="character">The character identity or display name.</param>
    /// <param name="itemId">The item definition identity.</param>
    /// <param name="amount">The positive amount to take.</param>
    /// <param name="isMoney">Whether the item is the game's currency.</param>
    /// <param name="requester">Who requested the repair, for the audit row.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What changed, or a stable failure after which nothing changed.</returns>
    public Task<Result<ItemRepairResult>> TakeAsync(
        string connectionString,
        PersistenceProvider provider,
        string character,
        Guid itemId,
        int amount,
        bool isMoney,
        string requester,
        CancellationToken cancellationToken = default
    ) =>
        RepairItemAsync(
            connectionString,
            provider,
            character,
            itemId,
            amount,
            isMoney,
            requester,
            give: false,
            maxStack: 1,
            cancellationToken
        );

    /// <summary>Previews or applies the reversal of one trade from its ledger entries.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="reference">The trade identity recorded on the ledger rows.</param>
    /// <param name="apply">Whether to write the reversed rows; <see langword="false"/> only previews.</param>
    /// <param name="requester">Who requested the repair, for the audit row.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The preview or applied result, or a stable failure after which nothing changed.</returns>
    public async Task<Result<UndoTradeResult>> UndoTradeAsync(
        string connectionString,
        PersistenceProvider provider,
        long reference,
        bool apply,
        string requester,
        CancellationToken cancellationToken = default
    )
    {
        if (reference <= 0)
        {
            return Result<UndoTradeResult>.Fail(
                HistoryErrors.InvalidRequestError("A positive trade reference is required.")
            );
        }

        using var held = apply ? ServerDatabaseLock.TryAcquire(connectionString, provider) : null;
        if (apply && held is null)
        {
            return Result<UndoTradeResult>.Fail(HistoryErrors.ConflictError(ServerIsRunning));
        }

        await using var store = EfPersistenceStore.Create(provider, connectionString);
        var entries = await store.History.ListByReferenceAsync(reference, cancellationToken).ConfigureAwait(false);
        if (entries.IsFailure)
        {
            return Result<UndoTradeResult>.Fail(HistoryErrors.PersistenceFailedError(entries.Error.Message));
        }

        if (entries.Value.Any(row => row.Reason == ItemHistoryReason.Repair))
        {
            return Result<UndoTradeResult>.Fail(AlreadyUndone(reference));
        }

        var moves = new List<(RepairMove Move, Guid TraceId)>();
        foreach (var row in entries.Value)
        {
            if (
                row.Reason != ItemHistoryReason.Trade
                || row.Kind != ItemHistoryKind.Moved
                || row.OtherCharacterId is not { } giver
                || row.After <= row.Before
            )
            {
                continue;
            }

            moves.Add(
                (
                    new RepairMove(
                        row.CharacterId,
                        string.Empty,
                        giver,
                        string.Empty,
                        row.ItemId,
                        row.Amount,
                        row.IsMoney
                    ),
                    row.TraceId
                )
            );
        }

        moves = Net(moves);
        if (moves.Count == 0)
        {
            return Result<UndoTradeResult>.Fail(
                HistoryErrors.NotFoundError(
                    $"No trade moves were recorded for reference {reference.ToString(CultureInfo.InvariantCulture)}."
                )
            );
        }

        var names = await LoadCharacterNamesAsync(store, cancellationToken).ConfigureAwait(false);
        var records = new Dictionary<Guid, (CharacterRecord Record, CharacterState State)>();
        foreach (
            var id in moves.SelectMany(move => new[] { move.Move.FromCharacterId, move.Move.ToCharacterId }).Distinct()
        )
        {
            var loaded = await store.Characters.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (loaded.IsFailure)
            {
                return Result<UndoTradeResult>.Fail(
                    HistoryErrors.NotFoundError($"Character {id} from the trade no longer exists.")
                );
            }

            records[id] = (loaded.Value, loaded.Value.State);
        }

        var described = new List<string>();
        var planned =
            new List<(RepairMove Move, Guid TraceId, int FromBefore, int FromAfter, int ToBefore, int ToAfter)>();
        var orderedMoves = moves
            .Select(move =>
                move.Move with
                {
                    FromName = NameOf(names, move.Move.FromCharacterId),
                    ToName = NameOf(names, move.Move.ToCharacterId),
                }
            )
            .Zip(moves.Select(move => move.TraceId), (move, trace) => (Move: move, Trace: trace));

        foreach (var (move, trace) in orderedMoves)
        {
            var from = records[move.FromCharacterId].State;
            var to = records[move.ToCharacterId].State;
            var fromBefore = TotalIn(from, move.ItemId);
            if (!TryRemoveItem(from, move.ItemId, move.Amount, out var fromNext))
            {
                return Result<UndoTradeResult>.Fail(
                    HistoryErrors.InsufficientItemsError(
                        $"{move.FromName} holds {fromBefore.ToString(CultureInfo.InvariantCulture)} of {move.ItemId:D}, not {move.Amount.ToString(CultureInfo.InvariantCulture)} to undo the trade."
                    )
                );
            }

            var toBefore = TotalIn(to, move.ItemId);
            if (!TryAddItem(to, move.ItemId, move.Amount, int.MaxValue, out var toNext))
            {
                return Result<UndoTradeResult>.Fail(
                    HistoryErrors.InventoryFullError(
                        $"{move.ToName} has no inventory room to receive {move.Amount.ToString(CultureInfo.InvariantCulture)} of {move.ItemId:D}."
                    )
                );
            }

            records[move.FromCharacterId] = (records[move.FromCharacterId].Record, fromNext);
            records[move.ToCharacterId] = (records[move.ToCharacterId].Record, toNext);
            planned.Add((move, trace, fromBefore, fromBefore - move.Amount, toBefore, toBefore + move.Amount));
            described.Add(
                $"{move.FromName} -> {move.ToName}: {move.ItemId:D} x{move.Amount.ToString(CultureInfo.InvariantCulture)}"
            );
        }

        var warning = apply
            ? $"Undoing trade {reference.ToString(CultureInfo.InvariantCulture)} reverses {described.Count.ToString(CultureInfo.InvariantCulture)} move(s): {string.Join("; ", described)}."
            : $"Preview of undoing trade {reference.ToString(CultureInfo.InvariantCulture)} ({described.Count.ToString(CultureInfo.InvariantCulture)} move(s)): {string.Join("; ", described)}. Nothing changed; pass --force to apply.";
        var publicMoves = planned.Select(entry => entry.Move).ToImmutableArray();
        if (!apply)
        {
            return Result<UndoTradeResult>.Ok(new UndoTradeResult(reference, false, publicMoves, warning, []));
        }

        var now = _timeProvider.GetUtcNow();
        var nextTick = await NextTickAsync(store, cancellationToken).ConfigureAwait(false);
        var written = new List<ItemHistoryRecord>();
        foreach (var (move, trace, fromBefore, fromAfter, toBefore, toAfter) in planned)
        {
            written.Add(
                new ItemHistoryRecord(
                    Guid.CreateVersion7(),
                    trace,
                    now,
                    nextTick,
                    ItemHistoryKind.Moved,
                    ItemHistoryReason.Repair,
                    move.IsMoney,
                    move.FromCharacterId,
                    move.ToCharacterId,
                    move.ItemId,
                    move.Amount,
                    fromBefore,
                    fromAfter,
                    reference,
                    null
                )
            );
            written.Add(
                new ItemHistoryRecord(
                    Guid.CreateVersion7(),
                    trace,
                    now,
                    nextTick,
                    ItemHistoryKind.Moved,
                    ItemHistoryReason.Repair,
                    move.IsMoney,
                    move.ToCharacterId,
                    move.FromCharacterId,
                    move.ItemId,
                    move.Amount,
                    toBefore,
                    toAfter,
                    reference,
                    null
                )
            );
        }

        var begun = await store.UnitOfWork.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (begun.IsFailure)
        {
            return Result<UndoTradeResult>.Fail(HistoryErrors.PersistenceFailedError(begun.Error.Message));
        }

        await using var transaction = begun.Value;

        // Asked again under the transaction: another administrator may have undone it meanwhile.
        var current = await store.History.ListByReferenceAsync(reference, cancellationToken).ConfigureAwait(false);
        if (current.IsFailure)
        {
            return Result<UndoTradeResult>.Fail(HistoryErrors.PersistenceFailedError(current.Error.Message));
        }

        if (current.Value.Any(row => row.Reason == ItemHistoryReason.Repair))
        {
            return Result<UndoTradeResult>.Fail(AlreadyUndone(reference));
        }

        foreach (var (id, value) in records)
        {
            var updated = value.Record.WithState(
                value.State,
                value.Record.ContentRevision,
                now,
                value.Record.LastSeenAt
            );
            var saved = await store
                .Characters.UpdateAsync(updated, value.Record.Version, cancellationToken)
                .ConfigureAwait(false);
            if (saved.IsFailure)
            {
                return Result<UndoTradeResult>.Fail(MapPersistence(saved.Error));
            }
        }

        var history = written.ToImmutableArray();
        var appended = await store.History.AppendBatchAsync(history, cancellationToken).ConfigureAwait(false);
        if (appended.IsFailure)
        {
            return Result<UndoTradeResult>.Fail(HistoryErrors.PersistenceFailedError(appended.Error.Message));
        }

        var audited = await store
            .AdminAudit.RecordAsync(
                AuditRow(
                    now,
                    requester,
                    "history undo-trade",
                    reference.ToString(CultureInfo.InvariantCulture),
                    "succeeded"
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (audited.IsFailure)
        {
            return Result<UndoTradeResult>.Fail(HistoryErrors.PersistenceFailedError(audited.Error.Message));
        }

        var committed = await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return committed.IsFailure
            ? Result<UndoTradeResult>.Fail(HistoryErrors.PersistenceFailedError(committed.Error.Message))
            : Result<UndoTradeResult>.Ok(new UndoTradeResult(reference, true, publicMoves, warning, history));
    }

    /// <summary>Removes ledger rows older than a cutoff by kind, for the retention policy.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="cutoff">Rows recorded before this time are removed.</param>
    /// <param name="kind">The kind to prune, or <see langword="null"/> for every kind.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How many rows were removed.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public async Task<Result<int>> PruneAsync(
        string connectionString,
        PersistenceProvider provider,
        DateTimeOffset cutoff,
        ItemHistoryKind? kind = null,
        CancellationToken cancellationToken = default
    )
    {
        await using var store = EfPersistenceStore.Create(provider, connectionString);
        var pruned = await store.History.PruneBeforeAsync(cutoff, kind, cancellationToken).ConfigureAwait(false);
        return pruned.IsFailure
            ? Result<int>.Fail(HistoryErrors.PersistenceFailedError(pruned.Error.Message))
            : Result<int>.Ok(pruned.Value);
    }
#pragma warning restore CA1822

    private async Task<Result<ItemRepairResult>> RepairItemAsync(
        string connectionString,
        PersistenceProvider provider,
        string character,
        Guid itemId,
        int amount,
        bool isMoney,
        string requester,
        bool give,
        int maxStack,
        CancellationToken cancellationToken
    )
    {
        if (itemId == Guid.Empty || amount <= 0 || maxStack <= 0 || string.IsNullOrWhiteSpace(requester))
        {
            return Result<ItemRepairResult>.Fail(
                HistoryErrors.InvalidRequestError(
                    "A non-empty item identity, positive amount and requester are required."
                )
            );
        }

        using var held = ServerDatabaseLock.TryAcquire(connectionString, provider);
        if (held is null)
        {
            return Result<ItemRepairResult>.Fail(HistoryErrors.ConflictError(ServerIsRunning));
        }

        await using var store = EfPersistenceStore.Create(provider, connectionString);
        var resolved = await ResolveCharacterAsync(store, character, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<ItemRepairResult>.Fail(resolved.Error);
        }

        var record = resolved.Value.Record;
        var before = TotalIn(record.State, itemId);
        CharacterState next;
        int after;
        if (give)
        {
            if ((long)before + amount > int.MaxValue || !TryAddItem(record.State, itemId, amount, maxStack, out next))
            {
                return Result<ItemRepairResult>.Fail(
                    HistoryErrors.InventoryFullError(
                        $"{resolved.Value.Name} has no inventory room for {amount.ToString(CultureInfo.InvariantCulture)} of {itemId:D}."
                    )
                );
            }

            after = before + amount;
        }
        else
        {
            if (!TryRemoveItem(record.State, itemId, amount, out next))
            {
                return Result<ItemRepairResult>.Fail(
                    HistoryErrors.InsufficientItemsError(
                        $"{resolved.Value.Name} holds {before.ToString(CultureInfo.InvariantCulture)} of {itemId:D}, not {amount.ToString(CultureInfo.InvariantCulture)}."
                    )
                );
            }

            after = before - amount;
        }

        var now = _timeProvider.GetUtcNow();
        var nextTick = await NextTickAsync(store, cancellationToken).ConfigureAwait(false);
        ItemHistoryRecord row = new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            now,
            nextTick,
            give ? ItemHistoryKind.Created : ItemHistoryKind.Destroyed,
            ItemHistoryReason.Admin,
            isMoney,
            record.Id,
            null,
            itemId,
            amount,
            before,
            after,
            0,
            null
        );

        var begun = await store.UnitOfWork.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (begun.IsFailure)
        {
            return Result<ItemRepairResult>.Fail(HistoryErrors.PersistenceFailedError(begun.Error.Message));
        }

        await using var transaction = begun.Value;
        var updated = record.WithState(next, record.ContentRevision, now, record.LastSeenAt);
        var saved = await store
            .Characters.UpdateAsync(updated, record.Version, cancellationToken)
            .ConfigureAwait(false);
        if (saved.IsFailure)
        {
            return Result<ItemRepairResult>.Fail(MapPersistence(saved.Error));
        }

        var appended = await store.History.AppendBatchAsync([row], cancellationToken).ConfigureAwait(false);
        if (appended.IsFailure)
        {
            return Result<ItemRepairResult>.Fail(HistoryErrors.PersistenceFailedError(appended.Error.Message));
        }

        var audited = await store
            .AdminAudit.RecordAsync(
                AuditRow(
                    now,
                    requester,
                    give ? "history give" : "history take",
                    $"{resolved.Value.Name}:{itemId:D}",
                    "succeeded"
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (audited.IsFailure)
        {
            return Result<ItemRepairResult>.Fail(HistoryErrors.PersistenceFailedError(audited.Error.Message));
        }

        var committed = await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return committed.IsFailure
            ? Result<ItemRepairResult>.Fail(HistoryErrors.PersistenceFailedError(committed.Error.Message))
            : Result<ItemRepairResult>.Ok(
                new ItemRepairResult(true, record.Id, resolved.Value.Name, itemId, amount, before, after, row)
            );
    }

    /// <summary>
    /// Offsets moves of one item that went both ways between the same two characters, such as money and its
    /// change, so the reversal never asks a character for more than the trade left them.
    /// </summary>
    private static List<(RepairMove Move, Guid TraceId)> Net(List<(RepairMove Move, Guid TraceId)> moves)
    {
        var net = new List<(RepairMove Move, Guid TraceId)>(moves.Count);
        foreach (
            var group in moves.GroupBy(entry =>
                entry.Move.FromCharacterId.CompareTo(entry.Move.ToCharacterId) < 0
                    ? (entry.Move.ItemId, Low: entry.Move.FromCharacterId, High: entry.Move.ToCharacterId)
                    : (entry.Move.ItemId, Low: entry.Move.ToCharacterId, High: entry.Move.FromCharacterId)
            )
        )
        {
            var amount = group.Sum(entry =>
                entry.Move.FromCharacterId == group.Key.Low ? entry.Move.Amount : -entry.Move.Amount
            );
            if (amount == 0)
            {
                continue;
            }

            var first = group.First(entry => entry.Move.FromCharacterId == group.Key.Low == (amount > 0));
            net.Add((first.Move with { Amount = Math.Abs(amount) }, first.TraceId));
        }

        return net;
    }

    private static Error AlreadyUndone(long reference) =>
        HistoryErrors.ConflictError($"Trade {reference.ToString(CultureInfo.InvariantCulture)} was already undone.");

    private static AdminAuditRecord AuditRow(
        DateTimeOffset now,
        string requester,
        string command,
        string target,
        string outcome
    ) =>
        new(
            Guid.CreateVersion7(),
            now,
            string.IsNullOrWhiteSpace(requester) ? "cli" : requester,
            Guid.Empty,
            HostRole,
            command,
            target,
            outcome,
            string.Empty
        );

    private static (DateTimeOffset From, DateTimeOffset To) DayRange(DateOnly day)
    {
        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        return (start, start.AddDays(1).AddTicks(-1));
    }

    private static async Task<long> NextTickAsync(EfPersistenceStore store, CancellationToken cancellationToken)
    {
        var all = await store.History.ListAllAsync(null, null, cancellationToken).ConfigureAwait(false);
        if (all.IsFailure || all.Value.IsEmpty)
        {
            return 0;
        }

        long max = 0;
        foreach (var row in all.Value)
        {
            if (row.Tick > max)
            {
                max = row.Tick;
            }
        }

        return max + 1;
    }

    private static async Task<Result<(Guid Id, string Name, CharacterRecord Record)>> ResolveCharacterAsync(
        EfPersistenceStore store,
        string key,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return Result<(Guid, string, CharacterRecord)>.Fail(
                HistoryErrors.InvalidRequestError("A character identity or name is required.")
            );
        }

        var entity = Guid.TryParse(key, out var id)
            ? await store
                .Context.Characters.AsNoTracking()
                .SingleOrDefaultAsync(character => character.Id == id, cancellationToken)
                .ConfigureAwait(false)
            : await store
                .Context.Characters.AsNoTracking()
                .SingleOrDefaultAsync(
                    character => character.NameNormalized == key.Trim().ToUpperInvariant(),
                    cancellationToken
                )
                .ConfigureAwait(false);
        if (entity is null)
        {
            return Result<(Guid, string, CharacterRecord)>.Fail(
                HistoryErrors.NotFoundError($"The character '{key}' does not exist.")
            );
        }

        var mapped = RecordMapping.ToRecord(entity);
        return mapped.IsFailure
            ? Result<(Guid, string, CharacterRecord)>.Fail(HistoryErrors.PersistenceFailedError(mapped.Error.Message))
            : Result<(Guid, string, CharacterRecord)>.Ok((entity.Id, entity.NameDisplay, mapped.Value));
    }

    private static async Task<Dictionary<Guid, (string Name, Guid AccountId)>> LoadCharacterNamesAsync(
        EfPersistenceStore store,
        CancellationToken cancellationToken
    )
    {
        var entities = await store
            .Context.Characters.AsNoTracking()
            .Select(character => new
            {
                character.Id,
                character.NameDisplay,
                character.AccountId,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var map = new Dictionary<Guid, (string, Guid)>(entities.Count);
        foreach (var entity in entities)
        {
            map[entity.Id] = (entity.NameDisplay, entity.AccountId);
        }

        return map;
    }

    private static async Task<ImmutableDictionary<Guid, string>> NamesForAsync(
        EfPersistenceStore store,
        ImmutableArray<ItemHistoryRecord> entries,
        CancellationToken cancellationToken
    )
    {
        if (entries.IsEmpty)
        {
            return [];
        }

        var all = await LoadCharacterNamesAsync(store, cancellationToken).ConfigureAwait(false);
        var builder = ImmutableDictionary.CreateBuilder<Guid, string>();
        foreach (var row in entries)
        {
            if (all.TryGetValue(row.CharacterId, out var name))
            {
                builder[row.CharacterId] = name.Name;
            }

            if (row.OtherCharacterId is { } other && all.TryGetValue(other, out var otherName))
            {
                builder[other] = otherName.Name;
            }
        }

        return builder.ToImmutable();
    }

    private static string NameOf(Dictionary<Guid, (string Name, Guid AccountId)> names, Guid id) =>
        names.TryGetValue(id, out var entry) ? entry.Name : id.ToString("D", CultureInfo.InvariantCulture);

    private static Guid? AccountOf(Dictionary<Guid, (string Name, Guid AccountId)> names, Guid id) =>
        names.TryGetValue(id, out var entry) ? entry.AccountId : null;

    private static int TotalIn(CharacterState state, Guid itemId)
    {
        var total = 0;
        foreach (var slot in state.Inventory)
        {
            if (!slot.IsEmpty && slot.Item.Value == itemId)
            {
                total += slot.Amount;
            }
        }

        return total;
    }

    private static bool TryAddItem(CharacterState state, Guid itemId, int amount, int maxStack, out CharacterState next)
    {
        var item = new ContentId<ItemDefinition>(itemId);
        var slots = state.Inventory;
        var remaining = amount;
        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            var slot = slots[index];
            if (!slot.IsEmpty && slot.Item.Value == itemId && slot.Amount < maxStack)
            {
                var added = Math.Min(remaining, maxStack - slot.Amount);
                slots = slots.SetItem(index, slot with { Amount = slot.Amount + added });
                remaining -= added;
            }
        }

        var occupied = new bool[InventorySlotState.Capacity];
        foreach (var slot in slots)
        {
            if (slot.Slot >= 0 && slot.Slot < occupied.Length)
            {
                occupied[slot.Slot] = true;
            }
        }

        for (var free = 0; free < occupied.Length && remaining > 0; free++)
        {
            if (!occupied[free])
            {
                var added = Math.Min(remaining, maxStack);
                slots = slots.Add(new InventorySlotState(free, item, added));
                remaining -= added;
            }
        }

        // All or nothing: a partial gift would not match the amount in the ledger.
        next = remaining == 0 ? state with { Inventory = slots } : state;
        return remaining == 0;
    }

    private static bool TryRemoveItem(CharacterState state, Guid itemId, int amount, out CharacterState next)
    {
        var remaining = amount;
        var keep = ImmutableArray.CreateBuilder<InventorySlotState>(state.Inventory.Length);
        foreach (var slot in state.Inventory.OrderBy(slot => slot.Slot))
        {
            if (slot.IsEmpty || slot.Item.Value != itemId || remaining == 0)
            {
                keep.Add(slot);
                continue;
            }

            if (slot.Amount <= remaining)
            {
                remaining -= slot.Amount;
                continue;
            }

            keep.Add(slot with { Amount = slot.Amount - remaining });
            remaining = 0;
        }

        if (remaining > 0)
        {
            next = state;
            return false;
        }

        next = state with { Inventory = keep.ToImmutable() };
        return true;
    }

    private static Error MapPersistence(Error error) =>
        error.Code == PersistenceErrors.Conflict ? HistoryErrors.ConflictError(error.Message)
        : error.Code == PersistenceErrors.InvalidState ? HistoryErrors.InvalidRequestError(error.Message)
        : HistoryErrors.PersistenceFailedError(error.Message);
}
