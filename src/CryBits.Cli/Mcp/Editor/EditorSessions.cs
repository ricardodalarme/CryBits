using System.Text.Json.Nodes;

namespace CryBits.Cli.Mcp.Editor;

/// <summary>One open project in a headless or attached live editor, and its transport.</summary>
internal sealed class EditorSession(Repository repository, string project) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IEditorTransport? _transport;

    public string Project { get; } = project;

    public bool IsRunning => _transport is { IsRunning: true };

    public bool IsLive => _transport is LiveEditorConnection;

    public async Task<JsonNode> OpenAsync(CancellationToken ct)
    {
        var process = await EditorProcess.StartAsync(repository, ct).ConfigureAwait(false);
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
        (var connection, var snapshot) = await LiveEditorConnection
            .AttachAsync(Project, client, ct)
            .ConfigureAwait(false);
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

/// <summary>
/// Owns every open headless editor for one MCP server, keyed by project folder.
/// </summary>
/// <remarks>
/// The MCP SDK creates a fresh tool object for each request, so all sessions live in this singleton. A
/// call that names no project uses the most recently opened one; calls can name a project path to work on
/// two projects at the same time. Disposing the registry (or closing the MCP server) closes every editor
/// process.
/// </remarks>
public sealed class EditorSessionRegistry(Repository repository) : IAsyncDisposable
{
    private readonly Lock _sync = new();
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Dictionary<string, EditorSession> _sessions = [with(StringComparer.Ordinal)];
    private string? _current;
    private int _pictures;
    private bool _disposed;

    /// <summary>The checkout that holds the editor program.</summary>
    public string Root => repository.Root;

    /// <summary>Opens a project folder in its own headless editor process.</summary>
    /// <param name="path">The project folder, relative to the checkout or absolute.</param>
    /// <param name="cancellationToken">Cancels the open.</param>
    /// <param name="discardChanges">Whether an editor already open on the folder may lose unsaved changes.</param>
    /// <returns>The snapshot after the editor opens.</returns>
    public async Task<JsonNode> OpenAsync(string path, CancellationToken cancellationToken, bool discardChanges = false)
    {
        var full = ResolvePath(path);
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EditorSession? previous;
            lock (_sync)
            {
                previous = _sessions.GetValueOrDefault(full);
            }

            if (previous is { IsRunning: true } && !discardChanges)
            {
                var state = await previous
                    .RequestAsync(new JsonObject { ["command"] = "snapshot" }, cancellationToken)
                    .ConfigureAwait(false);
                if (state["state"]?["dirty"]?.GetValue<bool>() == true)
                {
                    throw new InvalidOperationException(
                        $"The editor already open on '{full}' has unsaved changes. Save them first, or repeat with discardChanges=true to lose them."
                    );
                }
            }

            var session = new EditorSession(repository, full);
            try
            {
                var snapshot = await session.OpenAsync(cancellationToken).ConfigureAwait(false);
                lock (_sync)
                {
                    _sessions[full] = session;
                    _current = full;
                }

                // The old editor goes only once the new one works.
                if (previous is not null)
                {
                    await previous.CloseAsync().ConfigureAwait(false);
                }

                return snapshot;
            }
            catch
            {
                await session.CloseAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Connects to an already-open desktop editor window after the user agrees.</summary>
    /// <param name="path">The project folder, relative to the checkout or absolute.</param>
    /// <param name="client">The assistant name shown to the user.</param>
    /// <param name="cancellationToken">Cancels connecting or waiting for user confirmation.</param>
    /// <returns>The snapshot after attaching.</returns>
    public async Task<JsonNode> AttachAsync(string path, string client, CancellationToken cancellationToken)
    {
        var full = ResolvePath(path);
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EditorSession? previous;
            lock (_sync)
            {
                previous = _sessions.GetValueOrDefault(full);
            }

            var session = new EditorSession(repository, full);
            try
            {
                var snapshot = await session.AttachAsync(client, cancellationToken).ConfigureAwait(false);
                lock (_sync)
                {
                    _sessions[full] = session;
                    _current = full;
                }

                if (previous is not null)
                {
                    await previous.CloseAsync().ConfigureAwait(false);
                }

                return snapshot;
            }
            catch
            {
                await session.CloseAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Sends a command to the editor of one project.</summary>
    /// <param name="project">The project folder, or empty for the current project.</param>
    /// <param name="request">The editor command.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The editor result node.</returns>
    public Task<JsonNode> RequestAsync(string? project, JsonObject request, CancellationToken cancellationToken)
    {
        var session = ResolveSession(project);
        return session.RequestAsync(request, cancellationToken);
    }

    /// <summary>Builds a unique path for a picture taken by an agent.</summary>
    /// <returns>The absolute PNG path.</returns>
    public string NextPicturePath()
    {
        int number;
        lock (_sync)
        {
            number = ++_pictures;
        }

        var folder = Path.Combine(repository.Root, "artifacts", "play");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, FormattableString.Invariant($"editor-{Environment.ProcessId}-{number}.png"));
    }

    /// <summary>Closes one open editor, or every editor when no project is given.</summary>
    /// <param name="project">The project folder, or empty for all.</param>
    /// <param name="cancellationToken">Cancels the close.</param>
    /// <returns>A task that completes when the processes have stopped.</returns>
    public async Task CloseAsync(string? project, CancellationToken cancellationToken)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var closing = new List<EditorSession>();
            lock (_sync)
            {
                if (string.IsNullOrWhiteSpace(project))
                {
                    closing.AddRange(_sessions.Values);
                    _sessions.Clear();
                    _current = null;
                }
                else
                {
                    var full = ResolvePath(project);
                    if (_sessions.Remove(full, out var session))
                    {
                        closing.Add(session);
                    }

                    if (string.Equals(_current, full, StringComparison.Ordinal))
                    {
                        _current = _sessions.Keys.LastOrDefault();
                    }
                }
            }

            foreach (var session in closing)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Whether a project still has a running editor process.</summary>
    /// <param name="project">The project folder, or empty for the current project.</param>
    /// <returns><see langword="true"/> when that editor is running.</returns>
    public bool IsRunning(string? project = null)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                return _current is not null && _sessions.TryGetValue(_current, out var current) && current.IsRunning;
            }

            var full = ResolvePath(project);
            return _sessions.TryGetValue(full, out var session) && session.IsRunning;
        }
    }

    /// <summary>Closes every editor process.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            List<EditorSession> sessions;
            lock (_sync)
            {
                sessions = [.. _sessions.Values];
                _sessions.Clear();
                _current = null;
            }

            foreach (var session in sessions)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _lifecycle.Release();
        }

        _lifecycle.Dispose();
    }

    private EditorSession ResolveSession(string? project)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                if (_current is null || !_sessions.TryGetValue(_current, out var current))
                {
                    throw new InvalidOperationException(
                        "No project is open in the editor. Call editor_open_project first."
                    );
                }

                return current;
            }

            var full = ResolvePath(project);
            if (_sessions.TryGetValue(full, out var session))
            {
                _current = full;
                return session;
            }

            var open =
                _sessions.Count == 0
                    ? "No projects are open."
                    : "Open projects: " + string.Join(", ", _sessions.Keys.Order(StringComparer.Ordinal)) + ".";
            throw new InvalidOperationException(
                $"No editor is open for project '{full}'. Call editor_open_project first. {open}"
            );
        }
    }

    private string ResolvePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("A project folder path is required.");
        }

        var full = Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(repository.Root, path));
        full = Path.TrimEndingDirectorySeparator(full);
        return Directory.Exists(full)
            ? full
            : throw new InvalidOperationException($"Project folder '{full}' does not exist.");
    }
}
