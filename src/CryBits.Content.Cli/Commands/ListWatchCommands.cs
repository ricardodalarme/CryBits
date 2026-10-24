using CryBits.Content.Cli.Services;
using CryBits.Content.Client;
using CryBits.Core.Ids;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Content.Cli.Commands;

/// <summary>Lists revisions newest first.</summary>
public sealed class ListCommand : AsyncCommand<ListSettings>
{
    private readonly IContentClientFactory _clients;
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="clients">The client factory.</param>
    /// <param name="console">The output console.</param>
    public ListCommand(IContentClientFactory clients, IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(console);
        _clients = clients;
        _console = console;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, ListSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            using var client = _clients.Create(settings.Server, settings.Token);
            var page = await client.ListRevisionsAsync(settings.Offset, settings.Limit).ConfigureAwait(false);
            var rows = page.Revisions
                .Select(revision => new
                {
                    revision = revision.Revision,
                    status = revision.Status.ToString(),
                    parent = revision.ParentRevision,
                    createdAt = revision.CreatedAt,
                    createdBy = revision.CreatedBy,
                    live = revision.Live,
                })
                .ToArray();

            if (settings.Json)
            {
                _console.WriteLine(CliOutput.Json(new { total = page.Total, revisions = rows }));
                return 0;
            }

            if (rows.Length == 0)
            {
                _console.WriteLine("no revisions.");
                return 0;
            }

            foreach (var row in rows)
            {
                _console.WriteLine(
                    FormattableString.Invariant(
                        $"{row.revision} {row.status}{(row.live ? " (live)" : string.Empty)} {row.createdAt} {row.createdBy}"));
            }

            return 0;
        }
        catch (ContentClientException exception)
        {
            _console.WriteLine(
                settings.Json
                    ? CliOutput.Json(new { error = exception.ErrorCode, message = exception.Message })
                    : $"list failed: {exception.ErrorCode}: {exception.Message}");
            return 1;
        }
    }
}

/// <summary>Streams revision lifecycle changes until cancelled.</summary>
public sealed class WatchCommand : AsyncCommand<WatchSettings>
{
    private readonly IContentClientFactory _clients;
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="clients">The client factory.</param>
    /// <param name="console">The output console.</param>
    public WatchCommand(IContentClientFactory clients, IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(console);
        _clients = clients;
        _console = console;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, WatchSettings settings, CancellationToken cancellationToken)
    {
        using var source = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, args) =>
        {
            args.Cancel = true;
            source.Cancel();
        };
        Console.CancelKeyPress += cancel;

        try
        {
            using var client = _clients.Create(settings.Server, settings.Token);
            var after = CommandRevisions.Parse(settings.After);
            await foreach (var change in client.WatchRevisionsAsync(after, source.Token).ConfigureAwait(false))
            {
                _console.WriteLine(
                    settings.Json
                        ? CliOutput.Json(new
                        {
                            change = change.Change,
                            revision = change.Revision,
                            previousLive = change.PreviousLive,
                            at = change.At,
                        })
                        : FormattableString.Invariant(
                            $"{change.At} {change.Change} {change.Revision} (previous {change.PreviousLive})"));
            }

            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (ContentClientException exception)
        {
            _console.WriteLine(
                settings.Json
                    ? CliOutput.Json(new { error = exception.ErrorCode, message = exception.Message })
                    : $"watch failed: {exception.ErrorCode}: {exception.Message}");
            return 1;
        }
        catch (Grpc.Core.RpcException exception)
        {
            _console.WriteLine(
                settings.Json
                    ? CliOutput.Json(new { error = "unavailable", message = exception.Status.Detail })
                    : $"watch failed: {exception.Status.Detail}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }
}
