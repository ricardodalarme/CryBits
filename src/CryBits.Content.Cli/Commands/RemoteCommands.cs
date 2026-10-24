using CryBits.Content.Cli.Services;
using CryBits.Content.Client;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Content.Cli.Commands;

/// <summary>Compiles a local workspace and publishes the bundle to the content service.</summary>
public sealed class PublishCommand : AsyncCommand<PublishSettings>
{
    private readonly ContentBuildService _builds;
    private readonly IContentClientFactory _clients;
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="builds">The local build service.</param>
    /// <param name="clients">The client factory.</param>
    /// <param name="console">The output console.</param>
    public PublishCommand(
        ContentBuildService builds,
        IContentClientFactory clients,
        IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(builds);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(console);
        _builds = builds;
        _clients = clients;
        _console = console;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, PublishSettings settings, CancellationToken cancellationToken)
    {
        var assetRoot = settings.Assets ?? ContentBuildService.DefaultAssetRoot(settings.Path);
        var output = Path.Combine(Path.GetTempPath(), "crybits-cli-" + Path.GetRandomFileName() + ".cbz");
        try
        {
            var outcome = _builds.Build(
                settings.Path,
                assetRoot,
                output,
                CommandRevisions.Parse(settings.Revision));
            if (!outcome.Success)
            {
                _console.WriteLine(CliOutput.Format(outcome, settings.Json));
                return outcome.ExitCode;
            }

            using var client = _clients.Create(settings.Server, settings.Token);

            // Upload the authored source assets first. A bundle publish is verified and stored as-is,
            // but a later workspace publish needs the source bytes for textures and fonts.
            foreach (var relative in ContentAssetManifest.ReadPaths(settings.Path))
            {
                var path = ContentAssetManifest.Resolve(assetRoot, relative);
                var content = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
                var hash = CryBits.Core.Hashing.ContentHash.From(content);
                using var stream = new MemoryStream(content, writable: false);
                await client.UploadAssetAsync(hash, stream).ConfigureAwait(false);
            }

            var bytes = await File.ReadAllBytesAsync(output).ConfigureAwait(false);
            var revision = await client
                .PublishBundleAsync(outcome.Revision, CryBits.Core.Ids.ContentRevision.Empty, bytes)
                .ConfigureAwait(false);
            _console.WriteLine(
                settings.Json
                    ? CliOutput.Json(new { revision = revision.Revision, status = revision.Status.ToString() })
                    : $"published revision {revision.Revision} ({revision.Status}).");
            return 0;
        }
        catch (ContentClientException exception)
        {
            _console.WriteLine(
                settings.Json
                    ? CliOutput.Json(new { error = exception.ErrorCode, message = exception.Message })
                    : $"publish failed: {exception.ErrorCode}: {exception.Message}");
            return 1;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            _console.WriteLine(
                settings.Json
                    ? CliOutput.Json(new { error = "source_asset", message = exception.Message })
                    : $"publish failed: {exception.Message}");
            return 1;
        }
        finally
        {
            if (File.Exists(output))
            {
                File.Delete(output);
            }
        }
    }
}

/// <summary>Promotes a validated revision to live.</summary>
public sealed class PromoteCommand : AsyncCommand<RevisionActionSettings>
{
    private readonly IContentClientFactory _clients;
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="clients">The client factory.</param>
    /// <param name="console">The output console.</param>
    public PromoteCommand(IContentClientFactory clients, IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(console);
        _clients = clients;
        _console = console;
    }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(CommandContext context, RevisionActionSettings settings, CancellationToken cancellationToken) =>
        RunAsync(settings, rollback: false);

    internal async Task<int> RunAsync(RevisionActionSettings settings, bool rollback)
    {
        try
        {
            using var client = _clients.Create(settings.Server, settings.Token);
            var revision = CommandRevisions.Parse(settings.Revision);
            var result = rollback
                ? await client.RollbackAsync(revision).ConfigureAwait(false)
                : await client.PromoteAsync(revision).ConfigureAwait(false);

            _console.WriteLine(
                settings.Json
                    ? CliOutput.Json(new { revision = result.Revision, status = result.Status.ToString() })
                    : $"{(rollback ? "rolled back to" : "promoted")} revision {result.Revision}.");
            return 0;
        }
        catch (ContentClientException exception)
        {
            _console.WriteLine(
                settings.Json
                    ? CliOutput.Json(new { error = exception.ErrorCode, message = exception.Message })
                    : $"{settings.Revision}: {exception.ErrorCode}: {exception.Message}");
            return 1;
        }
    }
}

/// <summary>Rolls back to a previous revision.</summary>
public sealed class RollbackCommand : AsyncCommand<RevisionActionSettings>
{
    private readonly PromoteCommand _inner;

    /// <summary>Creates the command.</summary>
    /// <param name="clients">The client factory.</param>
    /// <param name="console">The output console.</param>
    public RollbackCommand(IContentClientFactory clients, IAnsiConsole console)
    {
        _inner = new PromoteCommand(clients, console);
    }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(CommandContext context, RevisionActionSettings settings, CancellationToken cancellationToken)
    {
        // Rollback shares the promotion protocol with a distinct audit action.
        return _inner.RunAsync(settings, rollback: true);
    }
}
