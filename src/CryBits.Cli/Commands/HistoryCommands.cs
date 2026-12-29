using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.History;
using CryBits.Persistence.Records;
using CryBits.Server.Zones;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Options shared by <c>history</c> subcommands.</summary>
public class HistoryConnectionSettings : LocalCommandSettings
{
    /// <summary>The database connection string.</summary>
    [CommandOption("--database <CONNECTION>")]
    public string Database { get; set; } = "Data Source=crybits.db";

    /// <summary>The database provider: <c>sqlite</c> or <c>postgres</c>, or empty to infer it.</summary>
    [CommandOption("--provider <PROVIDER>")]
    public string? Provider { get; set; }
}

/// <summary>Options of <c>history follow</c>.</summary>
public sealed class HistoryFollowSettings : HistoryConnectionSettings
{
    /// <summary>A trace, entry or item identity.</summary>
    [CommandArgument(0, "<key>")]
    public string Key { get; set; } = string.Empty;
}

/// <summary>Options of <c>history day</c>.</summary>
public sealed class HistoryDaySettings : HistoryConnectionSettings
{
    /// <summary>The character identity or display name.</summary>
    [CommandArgument(0, "<character>")]
    public string Character { get; set; } = string.Empty;

    /// <summary>The UTC day as yyyy-MM-dd, or empty for today.</summary>
    [CommandOption("--date <DATE>")]
    public string? Date { get; set; }
}

/// <summary>Options of <c>history report</c>.</summary>
public sealed class HistoryReportSettings : HistoryConnectionSettings
{
    /// <summary>The UTC day as yyyy-MM-dd, or empty for today.</summary>
    [CommandOption("--date <DATE>")]
    public string? Date { get; set; }

    /// <summary>A single money change at or above this amount raises an alert.</summary>
    [CommandOption("--large-money <AMOUNT>")]
    public long LargeMoney { get; set; } = HistoryAlertThresholds.DefaultSuddenJumpAmount;

    /// <summary>A day's money volume at or above this amount raises an alert.</summary>
    [CommandOption("--daily-money <AMOUNT>")]
    public long DailyMoney { get; set; } = HistoryAlertThresholds.DefaultDailyMoneyVolume;

    /// <summary>One-way money between characters of one account at or above this raises an alert.</summary>
    [CommandOption("--one-way-min <AMOUNT>")]
    public long OneWayMin { get; set; } = HistoryAlertThresholds.DefaultOneWayTransferMinimum;
}

/// <summary>Options of <c>history give</c> and <c>history take</c>.</summary>
public class HistoryItemSettings : HistoryConnectionSettings
{
    /// <summary>The character identity or display name.</summary>
    [CommandArgument(0, "<character>")]
    public string Character { get; set; } = string.Empty;

    /// <summary>The item definition identity.</summary>
    [CommandArgument(1, "<item>")]
    public string Item { get; set; } = string.Empty;

    /// <summary>The positive amount to give or take.</summary>
    [CommandArgument(2, "<amount>")]
    public int Amount { get; set; }

    /// <summary>Whether the item is the game's currency.</summary>
    [CommandOption("--money")]
    public bool Money { get; set; }

    /// <summary>Who requested the repair, for the audit row.</summary>
    [CommandOption("--requester <NAME>")]
    public string Requester { get; set; } = "cli";
}

/// <summary>Options of <c>history give</c>.</summary>
public sealed class HistoryGiveSettings : HistoryItemSettings
{
    /// <summary>The compiled game folder or bundle, which says what items exist and how they stack.</summary>
    [CommandOption("--game <PATH>")]
    public string? Game { get; set; }
}

/// <summary>Options of <c>history take</c>.</summary>
public sealed class HistoryTakeSettings : HistoryItemSettings;

/// <summary>Options of <c>history undo-trade</c>.</summary>
public sealed class HistoryUndoTradeSettings : HistoryConnectionSettings
{
    /// <summary>The trade reference recorded in the ledger.</summary>
    [CommandArgument(0, "<reference>")]
    public long Reference { get; set; }

    /// <summary>Apply the repair; without it the command only previews what would move.</summary>
    [CommandOption("--force")]
    public bool Force { get; set; }

    /// <summary>Who requested the repair, for the audit row.</summary>
    [CommandOption("--requester <NAME>")]
    public string Requester { get; set; } = "cli";
}

/// <summary>Options of <c>history prune</c>.</summary>
public sealed class HistoryPruneSettings : HistoryConnectionSettings
{
    /// <summary>Remove rows recorded before this UTC date (yyyy-MM-dd).</summary>
    [CommandOption("--before <DATE>")]
    public string Before { get; set; } = string.Empty;

    /// <summary>Limit the prune to one kind: created, moved or destroyed.</summary>
    [CommandOption("--kind <KIND>")]
    public string? Kind { get; set; }
}

/// <summary>Follows one item trace, ledger entry or item definition through the history.</summary>
public sealed class HistoryFollowCommand : AsyncCommand<HistoryFollowSettings>
{
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="console">The output console.</param>
    public HistoryFollowCommand(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        _console.Profile.Width = int.MaxValue;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        HistoryFollowSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (!HistoryCli.TryProvider(settings, out var provider, out var error))
        {
            _console.WriteLine("error[history.invalid_request]: " + error);
            return 1;
        }

        var result = await new HistoryService()
            .FollowAsync(settings.Database, provider, settings.Key, cancellationToken)
            .ConfigureAwait(false);
        if (result.IsFailure)
        {
            _console.WriteLine($"error[{result.Error.Code}]: {result.Error.Message}");
            return 1;
        }

        if (settings.Json)
        {
            _console.WriteLine(HistoryCli.Json(result.Value));
            return 0;
        }

        var lines = new List<string> { $"follow: {result.Value.Key} (matched by {result.Value.MatchedBy})" };
        foreach (var row in result.Value.Entries)
        {
            lines.Add(HistoryCli.Row(row, result.Value.Names));
        }

        if (lines.Count == 1)
        {
            lines.Add("(no entries)");
        }

        _console.WriteLine(string.Join(Environment.NewLine, lines));
        return 0;
    }
}

/// <summary>Shows one character's day from the ledger.</summary>
public sealed class HistoryDayCommand : AsyncCommand<HistoryDaySettings>
{
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="console">The output console.</param>
    public HistoryDayCommand(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        _console.Profile.Width = int.MaxValue;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        HistoryDaySettings settings,
        CancellationToken cancellationToken
    )
    {
        if (
            !HistoryCli.TryProvider(settings, out var provider, out var error)
            || !HistoryCli.TryDay(settings.Date, out var day, out error)
        )
        {
            _console.WriteLine("error[history.invalid_request]: " + error);
            return 1;
        }

        var result = await new HistoryService()
            .CharacterDayAsync(settings.Database, provider, settings.Character, day, cancellationToken)
            .ConfigureAwait(false);
        if (result.IsFailure)
        {
            _console.WriteLine($"error[{result.Error.Code}]: {result.Error.Message}");
            return 1;
        }

        if (settings.Json)
        {
            _console.WriteLine(HistoryCli.Json(result.Value));
            return 0;
        }

        var report = result.Value;
        var lines = new List<string>
        {
            $"character: {report.Name} ({report.CharacterId:D}) on {report.Day:yyyy-MM-dd}",
            $"items gained {report.ItemsGained}, lost {report.ItemsLost}; money gained {report.MoneyGained}, spent {report.MoneyLost}",
        };
        foreach (var row in report.Entries)
        {
            lines.Add(HistoryCli.Row(row, result.Value.Names));
        }

        _console.WriteLine(string.Join(Environment.NewLine, lines));
        return 0;
    }
}

/// <summary>Reports money by reason, richest characters and alerts.</summary>
public sealed class HistoryReportCommand : AsyncCommand<HistoryReportSettings>
{
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="console">The output console.</param>
    public HistoryReportCommand(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        _console.Profile.Width = int.MaxValue;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        HistoryReportSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (
            !HistoryCli.TryProvider(settings, out var provider, out var error)
            || !HistoryCli.TryDay(settings.Date, out var day, out error)
        )
        {
            _console.WriteLine("error[history.invalid_request]: " + error);
            return 1;
        }

        var result = await new HistoryService()
            .DailyReportAsync(
                settings.Database,
                provider,
                day,
                new HistoryAlertThresholds
                {
                    SuddenJumpAmount = settings.LargeMoney,
                    DailyMoneyVolume = settings.DailyMoney,
                    OneWayTransferMinimum = settings.OneWayMin,
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (result.IsFailure)
        {
            _console.WriteLine($"error[{result.Error.Code}]: {result.Error.Message}");
            return 1;
        }

        if (settings.Json)
        {
            _console.WriteLine(HistoryCli.Json(result.Value));
            return 0;
        }

        var report = result.Value;
        var lines = new List<string> { $"day: {report.Day:yyyy-MM-dd}", "money by reason:" };
        foreach (var row in report.MoneyByReason)
        {
            lines.Add($"  {row.Reason}: made {row.Made}, spent {row.Spent}");
        }

        lines.Add("richest characters:");
        foreach (var rich in report.Richest)
        {
            lines.Add($"  {rich.Name} ({rich.CharacterId:D}): {rich.Money}");
        }

        lines.Add("alerts:");
        foreach (var alert in report.Alerts)
        {
            lines.Add($"  [{alert.Code}] {alert.Message}");
        }

        _console.WriteLine(string.Join(Environment.NewLine, lines));
        return 0;
    }
}

/// <summary>Gives items or money to a character as a recorded repair.</summary>
public sealed class HistoryGiveCommand : AsyncCommand<HistoryGiveSettings>
{
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="console">The output console.</param>
    public HistoryGiveCommand(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        _console.Profile.Width = int.MaxValue;
    }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(
        CommandContext context,
        HistoryGiveSettings settings,
        CancellationToken cancellationToken
    ) => HistoryCli.RunItemRepairAsync(_console, settings, give: true, cancellationToken);
}

/// <summary>Takes items or money from a character as a recorded repair.</summary>
public sealed class HistoryTakeCommand : AsyncCommand<HistoryTakeSettings>
{
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="console">The output console.</param>
    public HistoryTakeCommand(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        _console.Profile.Width = int.MaxValue;
    }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(
        CommandContext context,
        HistoryTakeSettings settings,
        CancellationToken cancellationToken
    ) => HistoryCli.RunItemRepairAsync(_console, settings, give: false, cancellationToken);
}

/// <summary>Previews or applies the reversal of one trade.</summary>
public sealed class HistoryUndoTradeCommand : AsyncCommand<HistoryUndoTradeSettings>
{
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="console">The output console.</param>
    public HistoryUndoTradeCommand(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        _console.Profile.Width = int.MaxValue;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        HistoryUndoTradeSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (!HistoryCli.TryProvider(settings, out var provider, out var error))
        {
            _console.WriteLine("error[history.invalid_request]: " + error);
            return 1;
        }

        var result = await new HistoryService()
            .UndoTradeAsync(
                settings.Database,
                provider,
                settings.Reference,
                settings.Force,
                settings.Requester,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (result.IsFailure)
        {
            _console.WriteLine($"error[{result.Error.Code}]: {result.Error.Message}");
            return 1;
        }

        if (settings.Json)
        {
            _console.WriteLine(HistoryCli.Json(result.Value));
            return result.Value.Applied ? 0 : 2;
        }

        var lines = new List<string> { result.Value.Warning };
        foreach (var move in result.Value.Moves)
        {
            lines.Add(
                $"  {move.FromName} -> {move.ToName}: {move.ItemId:D} x{move.Amount.ToString(CultureInfo.InvariantCulture)}"
                    + (move.IsMoney ? " (money)" : string.Empty)
            );
        }

        if (!result.Value.Applied)
        {
            lines.Add("not applied: pass --force to undo the trade.");
        }

        _console.WriteLine(string.Join(Environment.NewLine, lines));
        return result.Value.Applied ? 0 : 2;
    }
}

/// <summary>Prunes ledger rows older than a date by kind.</summary>
public sealed class HistoryPruneCommand : AsyncCommand<HistoryPruneSettings>
{
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="console">The output console.</param>
    public HistoryPruneCommand(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        _console.Profile.Width = int.MaxValue;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        HistoryPruneSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (
            !HistoryCli.TryProvider(settings, out var provider, out var error)
            || !DateOnly.TryParse(settings.Before, CultureInfo.InvariantCulture, DateTimeStyles.None, out var before)
        )
        {
            _console.WriteLine(
                "error[history.invalid_request]: " + (error.Length > 0 ? error : "Give --before yyyy-MM-dd.")
            );
            return 1;
        }

        ItemHistoryKind? kind = null;
        if (!string.IsNullOrWhiteSpace(settings.Kind))
        {
            if (!Enum.TryParse<ItemHistoryKind>(settings.Kind, ignoreCase: true, out var parsed))
            {
                _console.WriteLine("error[history.invalid_request]: --kind must be created, moved or destroyed.");
                return 1;
            }

            kind = parsed;
        }

        var cutoff = new DateTimeOffset(before.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var result = await new HistoryService()
            .PruneAsync(settings.Database, provider, cutoff, kind, cancellationToken)
            .ConfigureAwait(false);
        if (result.IsFailure)
        {
            _console.WriteLine($"error[{result.Error.Code}]: {result.Error.Message}");
            return 1;
        }

        if (settings.Json)
        {
            _console.WriteLine(
                JsonSerializer.Serialize(new { success = true, removed = result.Value }, HistoryCli.JsonOptions)
            );
            return 0;
        }

        _console.WriteLine(
            $"pruned {result.Value.ToString(CultureInfo.InvariantCulture)} row(s) before {before:yyyy-MM-dd}"
        );
        return 0;
    }
}

internal static class HistoryCli
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    public static bool TryProvider(
        HistoryConnectionSettings settings,
        out PersistenceProvider provider,
        out string error
    )
    {
        if (!BackupCommand.TryResolveProvider(settings.Provider, settings.Database, out provider, out error))
        {
            return false;
        }

        return true;
    }

    public static bool TryDay(string? value, out DateOnly day, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            day = DateOnly.FromDateTime(TimeProvider.System.GetUtcNow().UtcDateTime);
            return true;
        }

        if (DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
        {
            return true;
        }

        error = $"--date '{value}' is not a yyyy-MM-dd day.";
        return false;
    }

    public static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    public static string Row(ItemHistoryRecord row, IReadOnlyDictionary<Guid, string>? names = null)
    {
        var character = NameOrId(names, row.CharacterId);
        var other = row.OtherCharacterId is { } value ? $" other {NameOrId(names, value)}" : string.Empty;
        var money = row.IsMoney ? " money" : string.Empty;
        var trade = row.Reference > 0 ? $" trade {row.Reference}" : string.Empty;
        return FormattableString.Invariant(
            $"#{row.Tick} {row.OccurredAt:u} trace {row.TraceId:D} entry {row.Id:D} {row.Kind}/{row.Reason} char {character}{other} item {row.ItemId:D} x{row.Amount} before {row.Before} after {row.After}{money}{trade}"
        );
    }

    private static string NameOrId(IReadOnlyDictionary<Guid, string>? names, Guid id) =>
        names is not null && names.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : id.ToString("D", CultureInfo.InvariantCulture);

    private static bool TryStackLimit(string? game, Guid itemId, out int maxStack, out string error)
    {
        maxStack = 0;
        if (string.IsNullOrWhiteSpace(game))
        {
            error = "Give --game <folder of the built game>, so the item can be checked.";
            return false;
        }

        try
        {
            var folder = File.Exists(game) ? Path.GetDirectoryName(Path.GetFullPath(game))! : game;
            var content = GameContent.Load(game, ModuleFolder.LoadContent(folder, new RpgShared()).Effects);
            if (!content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(itemId), out var item))
            {
                error = $"The game has no item {itemId:D}.";
                return false;
            }

            maxStack = item.Stackable ? item.MaxStack : 1;
            error = string.Empty;
            return true;
        }
        catch (Exception exception)
            when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            error = exception.Message;
            return false;
        }
    }

    public static async Task<int> RunItemRepairAsync(
        IAnsiConsole console,
        HistoryItemSettings settings,
        bool give,
        CancellationToken ct
    )
    {
        if (!TryProvider(settings, out var provider, out var error))
        {
            console.WriteLine("error[history.invalid_request]: " + error);
            return 1;
        }

        if (!Guid.TryParse(settings.Item, out var itemId) || itemId == Guid.Empty)
        {
            console.WriteLine("error[history.invalid_request]: Give the item definition identity as a GUID.");
            return 1;
        }

        var maxStack = 0;
        if (give && !TryStackLimit(((HistoryGiveSettings)settings).Game, itemId, out maxStack, out error))
        {
            console.WriteLine("error[history.invalid_request]: " + error);
            return 1;
        }

        var service = new HistoryService();
        var result = give
            ? await service
                .GiveAsync(
                    settings.Database,
                    provider,
                    settings.Character,
                    itemId,
                    settings.Amount,
                    settings.Money,
                    settings.Requester,
                    maxStack,
                    ct
                )
                .ConfigureAwait(false)
            : await service
                .TakeAsync(
                    settings.Database,
                    provider,
                    settings.Character,
                    itemId,
                    settings.Amount,
                    settings.Money,
                    settings.Requester,
                    ct
                )
                .ConfigureAwait(false);
        if (result.IsFailure)
        {
            console.WriteLine($"error[{result.Error.Code}]: {result.Error.Message}");
            return 1;
        }

        if (settings.Json)
        {
            console.WriteLine(Json(result.Value));
            return 0;
        }

        var value = result.Value;
        console.WriteLine(
            $"{(give ? "gave" : "took")} {value.Amount.ToString(CultureInfo.InvariantCulture)} of {value.ItemId:D} "
                + $"{(give ? "to" : "from")} {value.CharacterName} ({value.CharacterId:D}); balance {value.Before.ToString(CultureInfo.InvariantCulture)} -> {value.After.ToString(CultureInfo.InvariantCulture)}"
        );
        return 0;
    }
}
