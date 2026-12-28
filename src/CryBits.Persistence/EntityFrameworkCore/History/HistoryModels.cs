using System.Collections.Immutable;
using CryBits.Core.History;
using CryBits.Core.Results;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.EntityFrameworkCore.History;

/// <summary>Stable failure codes of the history queries and administrator repairs.</summary>
public static class HistoryErrors
{
    /// <summary>The named character, item, trace or trade is not in the ledger.</summary>
    public const string NotFound = "history.not_found";

    /// <summary>The request is incomplete or impossible.</summary>
    public const string InvalidRequest = "history.invalid_request";

    /// <summary>The character does not hold enough of the item.</summary>
    public const string InsufficientItems = "history.insufficient_items";

    /// <summary>The character's inventory has no room for the item.</summary>
    public const string InventoryFull = "history.inventory_full";

    /// <summary>The character row changed while the repair was being prepared.</summary>
    public const string Conflict = "history.conflict";

    /// <summary>Durable storage failed.</summary>
    public const string PersistenceFailed = "history.persistence_failed";

    /// <summary>Creates a not-found failure.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The failure.</returns>
    public static Error NotFoundError(string message) => new(NotFound, message);

    /// <summary>Creates an invalid-request failure.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The failure.</returns>
    public static Error InvalidRequestError(string message) => new(InvalidRequest, message);

    /// <summary>Creates an insufficient-items failure.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The failure.</returns>
    public static Error InsufficientItemsError(string message) => new(InsufficientItems, message);

    /// <summary>Creates an inventory-full failure.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The failure.</returns>
    public static Error InventoryFullError(string message) => new(InventoryFull, message);

    /// <summary>Creates a conflict failure.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The failure.</returns>
    public static Error ConflictError(string message) => new(Conflict, message);

    /// <summary>Creates a persistence failure.</summary>
    /// <param name="message">The detail.</param>
    /// <returns>The failure.</returns>
    public static Error PersistenceFailedError(string message) => new(PersistenceFailed, message);
}

/// <summary>The result of following an item, a trace or one ledger entry.</summary>
/// <param name="Key">The key that was followed.</param>
/// <param name="MatchedBy">How the key matched: <c>trace</c>, <c>entry</c> or <c>item</c>.</param>
/// <param name="Entries">The ledger rows, oldest first.</param>
/// <param name="Names">The display names of the characters the entries name.</param>
public sealed record HistoryTimeline(
    string Key,
    string MatchedBy,
    ImmutableArray<ItemHistoryRecord> Entries,
    ImmutableDictionary<Guid, string> Names
);

/// <summary>One character's day from the ledger.</summary>
/// <param name="CharacterId">The character identity.</param>
/// <param name="Name">The character display name.</param>
/// <param name="Day">The UTC day.</param>
/// <param name="Entries">The day's rows, oldest first.</param>
/// <param name="ItemsGained">Total non-money items gained.</param>
/// <param name="ItemsLost">Total non-money items lost.</param>
/// <param name="MoneyGained">Total money gained.</param>
/// <param name="MoneyLost">Total money lost.</param>
/// <param name="Names">The display names of the characters the entries name.</param>
public sealed record CharacterDayReport(
    Guid CharacterId,
    string Name,
    DateOnly Day,
    ImmutableArray<ItemHistoryRecord> Entries,
    long ItemsGained,
    long ItemsLost,
    long MoneyGained,
    long MoneyLost,
    ImmutableDictionary<Guid, string> Names
);

/// <summary>Money made and spent for one reason in a report.</summary>
/// <param name="Reason">The reason.</param>
/// <param name="Made">Money created.</param>
/// <param name="Spent">Money destroyed.</param>
public sealed record MoneyReasonTotal(ItemHistoryReason Reason, long Made, long Spent);

/// <summary>One character's current money from the latest money entry.</summary>
/// <param name="CharacterId">The character identity.</param>
/// <param name="Name">The display name.</param>
/// <param name="Money">The balance of the item the ledger marked as money.</param>
public sealed record RichestCharacter(Guid CharacterId, string Name, long Money);

/// <summary>One alert the report found.</summary>
/// <param name="Code">A stable alert code.</param>
/// <param name="Message">A sentence explaining the alert.</param>
public sealed record HistoryAlert(string Code, string Message);

/// <summary>Limits that decide when the report raises an alert.</summary>
public sealed record HistoryAlertThresholds
{
    /// <summary>The default amount of one money change that is a sudden jump.</summary>
    public const long DefaultSuddenJumpAmount = 1000;

    /// <summary>The default daily money volume that is worth an alert.</summary>
    public const long DefaultDailyMoneyVolume = 10_000;

    /// <summary>The default one-way transfer total between two accounts that is worth an alert.</summary>
    public const long DefaultOneWayTransferMinimum = 100;

    /// <summary>A single money change at or above this amount raises a sudden-jump alert.</summary>
    public long SuddenJumpAmount { get; init; } = DefaultSuddenJumpAmount;

    /// <summary>A day's made or spent money at or above this amount raises a volume alert.</summary>
    public long DailyMoneyVolume { get; init; } = DefaultDailyMoneyVolume;

    /// <summary>One-way money between characters of one account at or above this amount raises an alert.</summary>
    public long OneWayTransferMinimum { get; init; } = DefaultOneWayTransferMinimum;
}

/// <summary>The daily history report: money by reason, richest characters and alerts.</summary>
/// <param name="Day">The UTC day.</param>
/// <param name="MoneyByReason">Money made and spent per reason for the day.</param>
/// <param name="Richest">Characters ordered by current money, richest first.</param>
/// <param name="Alerts">The alerts found across the whole ledger.</param>
public sealed record HistoryDailyReport(
    DateOnly Day,
    ImmutableArray<MoneyReasonTotal> MoneyByReason,
    ImmutableArray<RichestCharacter> Richest,
    ImmutableArray<HistoryAlert> Alerts
);

/// <summary>One item or money movement a repair moves between two characters.</summary>
/// <param name="FromCharacterId">The character losing the items.</param>
/// <param name="FromName">The losing character's name.</param>
/// <param name="ToCharacterId">The character receiving the items.</param>
/// <param name="ToName">The receiving character's name.</param>
/// <param name="ItemId">The item definition.</param>
/// <param name="Amount">How many units.</param>
/// <param name="IsMoney">Whether the item is the game's currency.</param>
public sealed record RepairMove(
    Guid FromCharacterId,
    string FromName,
    Guid ToCharacterId,
    string ToName,
    Guid ItemId,
    int Amount,
    bool IsMoney
);

/// <summary>The outcome of an undo-trade preview or repair.</summary>
/// <param name="Reference">The trade identity.</param>
/// <param name="Applied">Whether the repair wrote the characters and ledger.</param>
/// <param name="Moves">The reverse moves.</param>
/// <param name="Warning">What the repair does and what would be lost.</param>
/// <param name="Written">The ledger rows the repair wrote.</param>
public sealed record UndoTradeResult(
    long Reference,
    bool Applied,
    ImmutableArray<RepairMove> Moves,
    string Warning,
    ImmutableArray<ItemHistoryRecord> Written
);

/// <summary>The outcome of a give or take repair.</summary>
/// <param name="Applied">Whether the repair wrote the character and ledger.</param>
/// <param name="CharacterId">The character identity.</param>
/// <param name="CharacterName">The character display name.</param>
/// <param name="ItemId">The item definition.</param>
/// <param name="Amount">How many units changed.</param>
/// <param name="Before">The character's count before.</param>
/// <param name="After">The character's count after.</param>
/// <param name="Written">The ledger row written.</param>
public sealed record ItemRepairResult(
    bool Applied,
    Guid CharacterId,
    string CharacterName,
    Guid ItemId,
    int Amount,
    int Before,
    int After,
    ItemHistoryRecord Written
);
