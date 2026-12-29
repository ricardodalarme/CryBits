using System.Collections.Immutable;
using System.Globalization;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.History;

/// <summary>
/// Queries item and money history timelines, character day logs and daily reports.
/// </summary>
public static class HistoryReader
{
    private const string AdminReason = "admin";
    private const string TradeReason = "trade";

    /// <summary>Follows one trace, one entry or one item definition through the ledger.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="key">A trace identity, an entry identity, or an item definition identity.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The timeline, or a stable failure.</returns>
    public static async Task<Result<HistoryTimeline>> FollowAsync(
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

    /// <summary>Returns one character's ledger day and totals.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="character">The character identity or display name.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The day report, or a stable failure.</returns>
    public static async Task<Result<CharacterDayReport>> CharacterDayAsync(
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

    /// <summary>Builds the daily report: money by reason, richest characters and alerts.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="thresholds">The alert limits, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The report, or a stable failure.</returns>
    public static async Task<Result<HistoryDailyReport>> DailyReportAsync(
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

        var made = new Dictionary<string, long>(StringComparer.Ordinal);
        var spent = new Dictionary<string, long>(StringComparer.Ordinal);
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

            if (row.Kind == ItemHistoryKind.Created && row.Reason != AdminReason)
            {
                var count = createdTraces.GetValueOrDefault(row.TraceId) + 1;
                createdTraces[row.TraceId] = count;
            }

            if (row.OccurredAt >= dayStart && row.OccurredAt < dayEnd)
            {
                if (row.IsMoney && (row.Kind == ItemHistoryKind.Created || row.Kind == ItemHistoryKind.Destroyed))
                {
                    var reason = row.Reason;
                    var bucket = row.Kind == ItemHistoryKind.Created ? made : spent;
                    bucket[reason] = bucket.GetValueOrDefault(reason) + row.Amount;
                    dayMoneyTotal += row.Amount;
                }
            }

            if (
                row.IsMoney
                && row.Reason == TradeReason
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
        var reasons = new SortedSet<string>(made.Keys, StringComparer.Ordinal);
        reasons.UnionWith(spent.Keys);
        foreach (var reason in reasons)
        {
            moneyByReason.Add(
                new MoneyReasonTotal(reason, made.GetValueOrDefault(reason), spent.GetValueOrDefault(reason))
            );
        }

        var richestList = richest
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key)
            .Take(20)
            .Select(pair => new RichestCharacter(pair.Key, NameOf(names, pair.Key), pair.Value))
            .ToImmutableArray();

        return Result<HistoryDailyReport>.Ok(new HistoryDailyReport(day, [.. moneyByReason], richestList, [.. alerts]));
    }

    internal static async Task<Result<(Guid Id, string Name, CharacterRecord Record)>> ResolveCharacterAsync(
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

    internal static async Task<Dictionary<Guid, (string Name, Guid AccountId)>> LoadCharacterNamesAsync(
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

    internal static string NameOf(Dictionary<Guid, (string Name, Guid AccountId)> names, Guid id) =>
        names.TryGetValue(id, out var entry) ? entry.Name : id.ToString("D", CultureInfo.InvariantCulture);

    private static (DateTimeOffset From, DateTimeOffset To) DayRange(DateOnly day)
    {
        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        return (start, start.AddDays(1).AddTicks(-1));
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

    private static Guid? AccountOf(Dictionary<Guid, (string Name, Guid AccountId)> names, Guid id) =>
        names.TryGetValue(id, out var entry) ? entry.AccountId : null;
}
