using CryBits.Persistence.EntityFrameworkCore.History;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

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

        var result = await HistoryReader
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
