using CryBits.Persistence.EntityFrameworkCore.History;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Options of <c>history follow</c>.</summary>
public sealed class HistoryFollowSettings : HistoryConnectionSettings
{
    /// <summary>A trace, entry or item identity.</summary>
    [CommandArgument(0, "<key>")]
    public string Key { get; set; } = string.Empty;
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

        var result = await HistoryReader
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
