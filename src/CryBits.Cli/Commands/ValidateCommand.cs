using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Validates an authoring root without contacting a server.</summary>
public sealed class ValidateCommand : AsyncCommand<ValidateSettings>
{
    private readonly ContentBuildService _builds;
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="builds">The local build service.</param>
    /// <param name="console">The output console.</param>
    public ValidateCommand(ContentBuildService builds, IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(builds);
        ArgumentNullException.ThrowIfNull(console);
        _builds = builds;
        _console = console;
    }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(
        CommandContext context,
        ValidateSettings settings,
        CancellationToken cancellationToken
    ) => Task.FromResult(Run(settings));

    private int Run(ValidateSettings settings)
    {
        var assetRoot = settings.Assets ?? ContentBuildService.DefaultAssetRoot(settings.Path);
        var outcome = _builds.Validate(settings.Path, assetRoot, CommandRevisions.Parse(settings.Revision));
        _console.WriteLine(CliOutput.Format(outcome, settings.Json));
        return outcome.ExitCode;
    }
}
