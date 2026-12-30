using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Panels.Agent;

/// <summary>
/// Serves one open editor window to a local AI assistant over a private named pipe after the user agrees
/// (ADR-084).
/// </summary>
/// <remarks>
/// The bridge exists only while the game maker explicitly enables assistant access on an open project.
/// Every connection requires the per-session secret token and user confirmation. All edits performed
/// while connected are grouped on the workspace session so one undo removes them, and the user can stop
/// the assistant at any time.
/// </remarks>
public sealed class EditorLiveAgentBridge : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly EditorAgent _agent;
    private readonly EditorAgentDialogs _dialogs;
    private readonly EditorAgentCommands _commands;
    private readonly string _project;
    private readonly string _token;
    private readonly CancellationTokenSource _lifetime = new();

    [SuppressMessage(
        "Usage",
        "CA2213:Disposable fields should be disposed",
        Justification = "Owned and disposed by ServeConnectionAsync; StopActiveConnection only cancels it."
    )]
    private CancellationTokenSource? _connectionCts;
    private readonly Lock _sync = new();
    private bool _disposed;

    /// <summary>Creates and starts the live bridge for an open editor window.</summary>
    /// <param name="window">The open editor window.</param>
    /// <param name="editor">The editor view model.</param>
    /// <param name="shell">Its shell view model.</param>
    /// <param name="project">The open project folder path.</param>
    /// <param name="headless">Whether the window runs on the Avalonia headless platform (tests).</param>
    public EditorLiveAgentBridge(
        ShellWindow window,
        EditorViewModel editor,
        ShellViewModel shell,
        string project,
        bool headless = false
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);

        _shell = shell;
        _project = CanonicalProjectPath(project);
        _dialogs = new EditorAgentDialogs();
        _agent = new EditorAgent(window, editor, _dialogs, headless);
        _commands = new EditorAgentCommands(_agent, editor, _dialogs, shell.Assistant.SetActivity);
        // Keep the pipe name short so macOS Unix domain socket paths stay under the 104-byte sun_path limit.
        PipeName = "cb-" + Guid.NewGuid().ToString("N")[..12];
        _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        DescriptorFile = DescriptorPath(_project);

        var initial = CreateServer();
        WriteDescriptor();
        _ = Task.Run(() => AcceptLoopAsync(initial, _lifetime.Token));
    }

    /// <summary>The local pipe name this bridge listens on.</summary>
    public string PipeName { get; }

    /// <summary>The discovery descriptor path written for this open project.</summary>
    public string DescriptorFile { get; }

    /// <summary>The folder where open editors advertise live assistant endpoints.</summary>
    public static string BridgeDirectory()
    {
        var custom = Environment.GetEnvironmentVariable("CRYBITS_EDITOR_BRIDGE_DIR");
        return string.IsNullOrWhiteSpace(custom) ? Path.Combine(Path.GetTempPath(), "crybits-live-editors") : custom;
    }

    /// <summary>Returns the descriptor file path for one project folder.</summary>
    /// <param name="project">The project folder path.</param>
    /// <returns>The absolute descriptor path.</returns>
    public static string DescriptorPath(string project)
    {
        var canonical = CanonicalProjectPath(project);
        var key = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? canonical.ToLowerInvariant() : canonical;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        return Path.Combine(BridgeDirectory(), hash + ".json");
    }

    /// <summary>Stops the active assistant connection immediately, without closing the editor.</summary>
    public void StopActiveConnection()
    {
        CancellationTokenSource? active;
        lock (_sync)
        {
            active = _connectionCts;
            _connectionCts = null;
        }

        if (active is not null)
        {
            try
            {
                active.Cancel();
            }
            catch (ObjectDisposedException) { }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopActiveConnection();
        try
        {
            _lifetime.Cancel();
        }
        catch (ObjectDisposedException) { }

        _lifetime.Dispose();
        DeleteDescriptor();
    }

    private NamedPipeServerStream CreateServer() =>
        new(
            PipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );

    private async Task AcceptLoopAsync(NamedPipeServerStream? first, CancellationToken ct)
    {
        var server = first;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                server ??= CreateServer();
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                await ServeConnectionAsync(server, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                // Client disconnected abruptly; wait for the next connection.
            }
            finally
            {
                if (server is not null)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                    server = null;
                }
            }
        }
    }

    private async Task ServeConnectionAsync(NamedPipeServerStream pipe, CancellationToken lifetimeToken)
    {
        using var connectionCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken);
        lock (_sync)
        {
            _connectionCts = connectionCts;
        }

        var connected = false;
        try
        {
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            await using var writer = new StreamWriter(
                pipe,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                leaveOpen: true
            )
            {
                AutoFlush = true,
            };

            var helloLine = await reader.ReadLineAsync(connectionCts.Token).ConfigureAwait(false);
            if (helloLine is null)
            {
                return;
            }

            JsonDocument hello;
            try
            {
                hello = JsonDocument.Parse(helloLine);
            }
            catch (JsonException exception)
            {
                await WriteReplyAsync(
                        writer,
                        new JsonObject { ["ok"] = false, ["error"] = "Invalid JSON: " + exception.Message },
                        connectionCts.Token
                    )
                    .ConfigureAwait(false);
                return;
            }

            using (hello)
            {
                var command = EditorAgentCommands.OptionalString(hello.RootElement, "command") ?? string.Empty;
                var token = EditorAgentCommands.OptionalString(hello.RootElement, "token") ?? string.Empty;
                var client = EditorAgentCommands.OptionalString(hello.RootElement, "client") is { Length: > 0 } name
                    ? name
                    : "AI assistant";

                if (
                    !string.Equals(command, "connect", StringComparison.Ordinal)
                    || !CryptographicOperations.FixedTimeEquals(
                        Encoding.UTF8.GetBytes(token),
                        Encoding.UTF8.GetBytes(_token)
                    )
                )
                {
                    await WriteReplyAsync(
                            writer,
                            new JsonObject { ["ok"] = false, ["error"] = "Unauthorized assistant connection." },
                            connectionCts.Token
                        )
                        .ConfigureAwait(false);
                    return;
                }

                var allowed = await Dispatcher
                    .UIThread.InvokeAsync(() => _shell.Assistant.RequestConsentAsync(client, connectionCts.Token))
                    .ConfigureAwait(false);
                if (!allowed)
                {
                    await WriteReplyAsync(
                            writer,
                            new JsonObject
                            {
                                ["ok"] = false,
                                ["error"] = "The user declined the AI assistant connection.",
                            },
                            connectionCts.Token
                        )
                        .ConfigureAwait(false);
                    return;
                }

                connected = true;
                var initial = await Dispatcher
                    .UIThread.InvokeAsync(async () =>
                    {
                        _shell.Assistant.OnConnected(client);
                        var snapshot = await _agent.SnapshotAsync(connectionCts.Token).ConfigureAwait(true);
                        return _commands.SerializeInitial(snapshot);
                    })
                    .ConfigureAwait(false);
                await WriteReplyAsync(
                        writer,
                        new JsonObject { ["ok"] = true, ["result"] = initial },
                        connectionCts.Token
                    )
                    .ConfigureAwait(false);
            }

            while (!connectionCts.Token.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(connectionCts.Token).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                JsonDocument request;
                try
                {
                    request = JsonDocument.Parse(line);
                }
                catch (JsonException exception)
                {
                    await WriteReplyAsync(
                            writer,
                            new JsonObject { ["ok"] = false, ["error"] = "Invalid JSON request: " + exception.Message },
                            connectionCts.Token
                        )
                        .ConfigureAwait(false);
                    continue;
                }

                using (request)
                {
                    var command = EditorAgentCommands.OptionalString(request.RootElement, "command") ?? string.Empty;
                    if (
                        string.Equals(command, "disconnect", StringComparison.Ordinal)
                        || string.Equals(command, "close", StringComparison.Ordinal)
                    )
                    {
                        await WriteReplyAsync(
                                writer,
                                new JsonObject
                                {
                                    ["ok"] = true,
                                    ["result"] = new JsonObject { ["disconnected"] = true },
                                },
                                connectionCts.Token
                            )
                            .ConfigureAwait(false);
                        break;
                    }

                    try
                    {
                        if (string.Equals(command, "picture", StringComparison.Ordinal))
                        {
                            var path = EditorAgentCommands.OptionalString(request.RootElement, "path")
                                ?? throw new InvalidOperationException("picture: a path is required.");
                            var bytes = await Dispatcher
                                .UIThread.InvokeAsync(() =>
                                {
                                    _shell.Assistant.SetActivity("Taking a picture of the editor");
                                    return _agent.Picture();
                                })
                                .GetTask()
                                .ConfigureAwait(false);
                            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                            await File.WriteAllBytesAsync(path, bytes, connectionCts.Token).ConfigureAwait(false);
                            await WriteReplyAsync(
                                    writer,
                                    new JsonObject
                                    {
                                        ["ok"] = true,
                                        ["result"] = new JsonObject { ["path"] = Path.GetFullPath(path) },
                                    },
                                    connectionCts.Token
                                )
                                .ConfigureAwait(false);
                            continue;
                        }

                        var result = await Dispatcher
                            .UIThread.InvokeAsync(() =>
                                ExecuteOnUiThreadAsync(command, request.RootElement, connectionCts.Token)
                            )
                            .ConfigureAwait(false);
                        await WriteReplyAsync(
                                writer,
                                new JsonObject { ["ok"] = true, ["result"] = result },
                                connectionCts.Token
                            )
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (connectionCts.IsCancellationRequested)
                    {
                        await TryWriteReplyAsync(
                                writer,
                                new JsonObject { ["ok"] = false, ["error"] = "Stopped by the user." }
                            )
                            .ConfigureAwait(false);
                        break;
                    }
                    catch (Exception exception)
                        when (exception
                                is InvalidOperationException
                                    or TimeoutException
                                    or IOException
                                    or UnauthorizedAccessException
                                    or ArgumentException
                        )
                    {
                        await WriteReplyAsync(
                                writer,
                                new JsonObject { ["ok"] = false, ["error"] = exception.Message },
                                connectionCts.Token
                            )
                            .ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_connectionCts, connectionCts))
                {
                    _connectionCts = null;
                }
            }

            if (connected)
            {
                await Dispatcher.UIThread.InvokeAsync(_shell.Assistant.OnDisconnected).GetTask().ConfigureAwait(false);
            }
        }
    }

    private Task<JsonNode> ExecuteOnUiThreadAsync(string command, JsonElement request, CancellationToken ct) =>
        _commands.ExecuteAsync(command, request, ct);

    private void WriteDescriptor()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DescriptorFile)!);
        var node = new JsonObject
        {
            ["pipe"] = PipeName,
            ["project"] = _project,
            ["pid"] = Environment.ProcessId,
            ["token"] = _token,
        };
        File.WriteAllText(DescriptorFile, node.ToJsonString());
    }

    private void DeleteDescriptor()
    {
        try
        {
            if (File.Exists(DescriptorFile))
            {
                File.Delete(DescriptorFile);
            }
        }
        catch (IOException) { }
    }

    private static string CanonicalProjectPath(string project) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(project));

    private static Task WriteReplyAsync(StreamWriter writer, JsonNode reply, CancellationToken ct) =>
        writer.WriteLineAsync(reply.ToJsonString().AsMemory(), ct);

    private static async Task TryWriteReplyAsync(StreamWriter writer, JsonNode reply)
    {
        try
        {
            await writer.WriteLineAsync(reply.ToJsonString()).ConfigureAwait(false);
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }
}
