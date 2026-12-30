using System.Globalization;
using System.Text.Json;
using CryBits.Persistence.EntityFrameworkCore.History;
using CryBits.Persistence.Records;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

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
        var result = await HistoryWriter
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
