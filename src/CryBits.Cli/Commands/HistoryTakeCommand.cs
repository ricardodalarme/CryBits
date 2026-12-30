using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Options of <c>history take</c>.</summary>
public sealed class HistoryTakeSettings : HistoryItemSettings;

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
