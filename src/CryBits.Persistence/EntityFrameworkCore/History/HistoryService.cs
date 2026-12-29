using CryBits.Core.Results;
using CryBits.Persistence.Records;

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
    public Task<Result<HistoryTimeline>> FollowAsync(
        string connectionString,
        PersistenceProvider provider,
        string key,
        CancellationToken cancellationToken = default
    ) => HistoryReader.FollowAsync(connectionString, provider, key, cancellationToken);

    /// <summary>Returns one character's ledger day and totals.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="character">The character identity or display name.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The day report, or a stable failure.</returns>
    public Task<Result<CharacterDayReport>> CharacterDayAsync(
        string connectionString,
        PersistenceProvider provider,
        string character,
        DateOnly day,
        CancellationToken cancellationToken = default
    ) => HistoryReader.CharacterDayAsync(connectionString, provider, character, day, cancellationToken);

    /// <summary>Builds the daily report: money by reason, richest characters and alerts.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="thresholds">The alert limits, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The report, or a stable failure.</returns>
    public Task<Result<HistoryDailyReport>> DailyReportAsync(
        string connectionString,
        PersistenceProvider provider,
        DateOnly day,
        HistoryAlertThresholds? thresholds = null,
        CancellationToken cancellationToken = default
    ) => HistoryReader.DailyReportAsync(connectionString, provider, day, thresholds, cancellationToken);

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
        HistoryWriter.GiveAsync(
            connectionString,
            provider,
            character,
            itemId,
            amount,
            isMoney,
            requester,
            maxStack,
            _timeProvider,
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
        HistoryWriter.TakeAsync(
            connectionString,
            provider,
            character,
            itemId,
            amount,
            isMoney,
            requester,
            _timeProvider,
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
    public Task<Result<UndoTradeResult>> UndoTradeAsync(
        string connectionString,
        PersistenceProvider provider,
        long reference,
        bool apply,
        string requester,
        CancellationToken cancellationToken = default
    ) =>
        HistoryWriter.UndoTradeAsync(
            connectionString,
            provider,
            reference,
            apply,
            requester,
            _timeProvider,
            cancellationToken
        );

    /// <summary>Removes ledger rows older than a cutoff by kind, for the retention policy.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="cutoff">Rows recorded before this time are removed.</param>
    /// <param name="kind">The kind to prune, or <see langword="null"/> for every kind.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How many rows were removed.</returns>
    public Task<Result<int>> PruneAsync(
        string connectionString,
        PersistenceProvider provider,
        DateTimeOffset cutoff,
        ItemHistoryKind? kind = null,
        CancellationToken cancellationToken = default
    ) => HistoryWriter.PruneAsync(connectionString, provider, cutoff, kind, cancellationToken);
}
