using CryBits.Persistence.EntityFrameworkCore.History;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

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

        var result = await HistoryReader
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
