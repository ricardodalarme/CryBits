using CryBits.Cli.Services;
using CryBits.Core.Ids;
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

/// <summary>Parses optional revisions for commands.</summary>
public static class CommandRevisions
{
    /// <summary>Parses a revision option.</summary>
    /// <param name="value">The option value, or <see langword="null"/>.</param>
    /// <returns>The revision, or empty when the option is absent.</returns>
    /// <exception cref="ArgumentException">The value is not a revision UUID.</exception>
    public static ContentRevision Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ContentRevision.Empty;
        }

        return Guid.TryParse(value, out var id) && id != Guid.Empty
            ? new ContentRevision(id)
            : throw new ArgumentException($"'{value}' is not a content revision UUID.");
    }
}
