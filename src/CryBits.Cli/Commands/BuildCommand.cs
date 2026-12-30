using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Builds a deterministic bundle without contacting a server.</summary>
public sealed class BuildCommand : AsyncCommand<BuildSettings>
{
    private readonly ContentBuildService _builds;
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="builds">The local build service.</param>
    /// <param name="console">The output console.</param>
    public BuildCommand(ContentBuildService builds, IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(builds);
        ArgumentNullException.ThrowIfNull(console);
        _builds = builds;
        _console = console;
    }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(
        CommandContext context,
        BuildSettings settings,
        CancellationToken cancellationToken
    )
    {
        var assetRoot = settings.Assets ?? ContentBuildService.DefaultAssetRoot(settings.Path);
        var outcome = _builds.Build(
            settings.Path,
            assetRoot,
            settings.Output,
            CommandRevisions.Parse(settings.Revision),
            settings.Modules
        );
        _console.WriteLine(CliOutput.Format(outcome, settings.Json));
        return Task.FromResult(outcome.ExitCode);
    }
}
