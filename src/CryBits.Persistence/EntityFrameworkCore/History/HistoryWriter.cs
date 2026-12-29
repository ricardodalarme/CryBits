using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.Records;

namespace CryBits.Persistence.EntityFrameworkCore.History;

/// <summary>
/// Applies administrator item and trade repairs and prunes old history ledger rows.
/// </summary>
public static class HistoryWriter
{
    private const byte HostRole = 3;
    private const string AdminReason = "admin";
    private const string RepairReason = "repair";
    private const string TradeReason = "trade";
    private const string ServerIsRunning = "The server is using this database. Stop it, then run the repair again.";

    /// <summary>Gives items or money to a character as an administrator repair.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="character">The character identity or display name.</param>
    /// <param name="itemId">The item definition identity.</param>
    /// <param name="amount">The positive amount to give.</param>
    /// <param name="isMoney">Whether the item is the game's currency.</param>
    /// <param name="requester">Who requested the repair, for the audit row.</param>
    /// <param name="maxStack">The most one inventory slot may hold of the item: one when it does not stack.</param>
    /// <param name="timeProvider">The clock for timestamps, or <see langword="null"/> for the system clock.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What changed, or a stable failure after which nothing changed.</returns>
    public static Task<Result<ItemRepairResult>> GiveAsync(
        string connectionString,
        PersistenceProvider provider,
        string character,
        Guid itemId,
        int amount,
        bool isMoney,
        string requester,
        int maxStack,
        TimeProvider? timeProvider = null,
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
            timeProvider ?? TimeProvider.System,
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
    /// <param name="timeProvider">The clock for timestamps, or <see langword="null"/> for the system clock.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What changed, or a stable failure after which nothing changed.</returns>
    public static Task<Result<ItemRepairResult>> TakeAsync(
        string connectionString,
        PersistenceProvider provider,
        string character,
        Guid itemId,
        int amount,
        bool isMoney,
        string requester,
        TimeProvider? timeProvider = null,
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
            timeProvider ?? TimeProvider.System,
            cancellationToken
        );

    /// <summary>Previews or applies the reversal of one trade from its ledger entries.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="reference">The trade identity recorded on the ledger rows.</param>
    /// <param name="apply">Whether to write the reversed rows; <see langword="false"/> only previews.</param>
    /// <param name="requester">Who requested the repair, for the audit row.</param>
    /// <param name="timeProvider">The clock for timestamps, or <see langword="null"/> for the system clock.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The preview or applied result, or a stable failure after which nothing changed.</returns>
    public static async Task<Result<UndoTradeResult>> UndoTradeAsync(
        string connectionString,
        PersistenceProvider provider,
        long reference,
        bool apply,
        string requester,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default
    )
    {
        timeProvider ??= TimeProvider.System;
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

        if (entries.Value.Any(row => row.Reason == RepairReason))
        {
            return Result<UndoTradeResult>.Fail(AlreadyUndone(reference));
        }

        var moves = new List<(RepairMove Move, Guid TraceId)>();
        foreach (var row in entries.Value)
        {
            if (
                row.Reason != TradeReason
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

        var names = await HistoryReader.LoadCharacterNamesAsync(store, cancellationToken).ConfigureAwait(false);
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
                    FromName = HistoryReader.NameOf(names, move.Move.FromCharacterId),
                    ToName = HistoryReader.NameOf(names, move.Move.ToCharacterId),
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

        var now = timeProvider.GetUtcNow();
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
                    RepairReason,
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
                    RepairReason,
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

        if (current.Value.Any(row => row.Reason == RepairReason))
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
    public static async Task<Result<int>> PruneAsync(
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

    private static async Task<Result<ItemRepairResult>> RepairItemAsync(
        string connectionString,
        PersistenceProvider provider,
        string character,
        Guid itemId,
        int amount,
        bool isMoney,
        string requester,
        bool give,
        int maxStack,
        TimeProvider timeProvider,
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
        var resolved = await HistoryReader
            .ResolveCharacterAsync(store, character, cancellationToken)
            .ConfigureAwait(false);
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

        var now = timeProvider.GetUtcNow();
        var nextTick = await NextTickAsync(store, cancellationToken).ConfigureAwait(false);
        ItemHistoryRecord row = new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            now,
            nextTick,
            give ? ItemHistoryKind.Created : ItemHistoryKind.Destroyed,
            AdminReason,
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
