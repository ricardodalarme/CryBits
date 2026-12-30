using System.Text.Json.Nodes;

namespace CryBits.Cli.Mcp.Editor;

/// <summary>One open project in a headless or attached live editor, and its transport.</summary>
internal sealed class EditorSession(Repository repository, string project) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private EditorConnection? _transport;

    public string Project { get; } = project;

    public bool IsRunning => _transport is { IsRunning: true };

    public bool IsLive => _transport is { IsLive: true };

    public async Task<JsonNode> OpenAsync(CancellationToken ct)
    {
        var process = await EditorConnection.StartAsync(repository, ct).ConfigureAwait(false);
        _transport = process;
        try
        {
            return await process
                .RequestAsync(new JsonObject { ["command"] = "open", ["path"] = Project }, ct)
                .ConfigureAwait(false);
        }
        catch
        {
            await process.DisposeAsync().ConfigureAwait(false);
            _transport = null;
            throw;
        }
    }

    public async Task<JsonNode> AttachAsync(string client, CancellationToken ct)
    {
        (var connection, var snapshot) = await EditorConnection.AttachAsync(Project, client, ct).ConfigureAwait(false);
        _transport = connection;
        return snapshot;
    }

    public async Task<JsonNode> RequestAsync(JsonObject request, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var transport = _transport
                ?? throw new InvalidOperationException(
                    $"No editor is open for project '{Project}'. Call editor_open_project or editor_attach first."
                );
            return await transport.RequestAsync(request, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task CloseAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var transport = _transport;
            _transport = null;
            if (transport is not null)
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}
