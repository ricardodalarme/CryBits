using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Options of <c>history give</c>.</summary>
public sealed class HistoryGiveSettings : HistoryItemSettings
{
    /// <summary>The compiled game folder or bundle, which says what items exist and how they stack.</summary>
    [CommandOption("--game <PATH>")]
    public string? Game { get; set; }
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
