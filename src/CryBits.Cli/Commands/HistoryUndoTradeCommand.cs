using System.Globalization;
using CryBits.Persistence.EntityFrameworkCore.History;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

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

        var result = await HistoryWriter
            .UndoTradeAsync(
                settings.Database,
                provider,
                settings.Reference,
                settings.Force,
                settings.Requester,
                cancellationToken: cancellationToken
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
