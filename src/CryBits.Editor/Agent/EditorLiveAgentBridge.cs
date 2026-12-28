using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;

namespace CryBits.Editor.Agent;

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
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly ShellViewModel _shell;
    private readonly EditorAgent _agent;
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
    private EditorSnapshot? _last;
    private bool _disposed;

    /// <summary>Creates and starts the live bridge for an open editor window.</summary>
    /// <param name="window">The open editor window.</param>
    /// <param name="shell">Its shell view model.</param>
    /// <param name="project">The open project folder path.</param>
    /// <param name="headless">Whether the window runs on the Avalonia headless platform (tests).</param>
    public EditorLiveAgentBridge(ShellWindow window, ShellViewModel shell, string project, bool headless = false)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);

        _shell = shell;
        _project = CanonicalProjectPath(project);
        _agent = new EditorAgent(window, shell, new EditorAgentDialogs(), headless);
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
                var command = OptionalString(hello.RootElement, "command") ?? string.Empty;
                var token = OptionalString(hello.RootElement, "token") ?? string.Empty;
                var client = OptionalString(hello.RootElement, "client") is { Length: > 0 } name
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
                    .UIThread.InvokeAsync(() => _shell.RequestAssistantConsentAsync(client, connectionCts.Token))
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
                    .UIThread.InvokeAsync(() =>
                    {
                        _shell.OnAssistantConnected(client);
                        return _agent.SnapshotAsync(connectionCts.Token);
                    })
                    .ConfigureAwait(false);
                _last = initial;
                await WriteReplyAsync(
                        writer,
                        new JsonObject { ["ok"] = true, ["result"] = Serialize(initial) },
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
                    var command = OptionalString(request.RootElement, "command") ?? string.Empty;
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
                            var path = OptionalString(request.RootElement, "path")
                                ?? throw new InvalidOperationException("picture: a path is required.");
                            var bytes = await Dispatcher
                                .UIThread.InvokeAsync(() =>
                                {
                                    _shell.SetAssistantActivity("Taking a picture of the editor");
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
                await Dispatcher.UIThread.InvokeAsync(_shell.OnAssistantDisconnected).GetTask().ConfigureAwait(false);
            }
        }
    }

    private async Task<JsonNode> ExecuteOnUiThreadAsync(string command, JsonElement request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        switch (command)
        {
            case "snapshot":
            {
                _shell.SetAssistantActivity("Reading editor state");
                var snapshot = await _agent.SnapshotAsync(ct).ConfigureAwait(true);
                _last = snapshot;
                return Serialize(snapshot);
            }
            case "begin_group":
            {
                var label = OptionalString(request, "label") ?? "Working";
                _shell.BeginAssistantUndoGroup(label);
                return new JsonObject { ["grouped"] = true, ["label"] = label };
            }
            case "end_group":
            {
                _shell.EndAssistantUndoGroup();
                return new JsonObject { ["grouped"] = false };
            }
            case "create_map":
            {
                var name = OptionalString(request, "name")
                    ?? throw new InvalidOperationException("create_map: a map name is required.");
                var width = OptionalInt(request, "width", 20);
                var height = OptionalInt(request, "height", 15);
                _shell.SetAssistantActivity($"Creating map '{name}' ({width}x{height})");
                var snapshot = await _agent.CreateMapAsync(name, width, height, ct).ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "paint_tiles":
            {
                var x = OptionalInt(request, "x", 0);
                var y = OptionalInt(request, "y", 0);
                var width = OptionalInt(request, "width", 1);
                var height = OptionalInt(request, "height", 1);
                var sourceX = OptionalInt(request, "sourceX", 0);
                var sourceY = OptionalInt(request, "sourceY", 0);
                var layer = OptionalInt(request, "layer", 0);
                _shell.SetAssistantActivity(
                    FormattableString.Invariant($"Painting {width}x{height} tiles at ({x}, {y})")
                );
                var snapshot = await _agent
                    .PaintTilesAsync(x, y, width, height, sourceX, sourceY, layer, ct)
                    .ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "click":
            {
                var name = OptionalString(request, "name")
                    ?? throw new InvalidOperationException("click: a control name is required.");
                _shell.SetAssistantActivity($"Clicking '{name}'");
                var snapshot = await _agent.ClickAsync(name, ct).ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "type":
            {
                var text = OptionalString(request, "text") ?? string.Empty;
                var name = OptionalString(request, "name");
                var commit = OptionalBool(request, "commit");
                _shell.SetAssistantActivity(
                    string.IsNullOrWhiteSpace(name) ? "Typing in editor" : $"Typing in '{name}'"
                );
                var snapshot = await _agent.TypeAsync(text, name, commit, ct).ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "choose":
            {
                var name = OptionalString(request, "name")
                    ?? throw new InvalidOperationException("choose: a control name is required.");
                var value = OptionalString(request, "value")
                    ?? throw new InvalidOperationException("choose: a value is required.");
                _shell.SetAssistantActivity($"Choosing '{value}' in '{name}'");
                var snapshot = await _agent.ChooseAsync(name, value, ct).ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "press":
            {
                var key = OptionalString(request, "key")
                    ?? throw new InvalidOperationException("press_key: a key is required.");
                _shell.SetAssistantActivity($"Pressing {key}");
                var snapshot = await _agent
                    .PressAsync(key, OptionalString(request, "modifiers"), ct)
                    .ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "scroll":
            {
                var name = OptionalString(request, "name")
                    ?? throw new InvalidOperationException("scroll: a control name is required.");
                var delta = OptionalInt(request, "delta", 0);
                var horizontal = OptionalBool(request, "horizontal");
                _shell.SetAssistantActivity($"Scrolling '{name}'");
                var snapshot = await _agent.ScrollAsync(name, delta, horizontal, ct).ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "wait":
            {
                var seconds = OptionalDouble(request, "seconds", 30);
                _shell.SetAssistantActivity("Waiting for editor");
                var snapshot = await _agent
                    .WaitForAsync(
                        OptionalString(request, "name"),
                        OptionalString(request, "text"),
                        OptionalBool(request, "absent"),
                        seconds,
                        ct
                    )
                    .ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            default:
                throw new InvalidOperationException($"Unknown editor command '{command}'.");
        }
    }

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

    private JsonObject Diff(EditorSnapshot? previous, EditorSnapshot current)
    {
        _last = current;
        var changed = new JsonObject();
        if (previous is null)
        {
            changed["state"] = JsonSerializer.SerializeToNode(current.State, Json);
            changed["added"] = JsonSerializer.SerializeToNode(current.Controls, Json);
            changed["removed"] = new JsonArray();
            changed["updated"] = new JsonArray();
            return changed;
        }

        var newState = JsonSerializer.SerializeToNode(current.State, Json)!.AsObject();
        var oldState = JsonSerializer.SerializeToNode(previous.State, Json)!.AsObject();
        var stateChanges = new JsonObject();
        foreach (var pair in newState)
        {
            if (!JsonNode.DeepEquals(oldState[pair.Key], pair.Value))
            {
                stateChanges[pair.Key] = pair.Value?.DeepClone();
            }
        }

        if (stateChanges.Count > 0)
        {
            changed["state"] = stateChanges;
        }

        var oldControls = previous.Controls.ToDictionary(static c => c.Name, StringComparer.Ordinal);
        var newControls = current.Controls.ToDictionary(static c => c.Name, StringComparer.Ordinal);
        var added = new JsonArray();
        foreach (var control in current.Controls.Where(control => !oldControls.ContainsKey(control.Name)))
        {
            added.Add(JsonSerializer.SerializeToNode(control, Json));
        }

        var removed = new JsonArray();
        foreach (var control in previous.Controls.Where(control => !newControls.ContainsKey(control.Name)))
        {
            removed.Add(new JsonObject { ["name"] = control.Name, ["kind"] = control.Kind });
        }

        var updated = new JsonArray();
        foreach (var control in current.Controls)
        {
            if (oldControls.TryGetValue(control.Name, out var before) && !before.Equals(control))
            {
                updated.Add(JsonSerializer.SerializeToNode(control, Json));
            }
        }

        if (added.Count > 0)
        {
            changed["added"] = added;
        }

        if (removed.Count > 0)
        {
            changed["removed"] = removed;
        }

        if (updated.Count > 0)
        {
            changed["updated"] = updated;
        }

        return changed;
    }

    private static JsonNode Serialize(EditorSnapshot snapshot) =>
        JsonSerializer.SerializeToNode(snapshot, Json) ?? new JsonObject();

    private static string? OptionalString(JsonElement request, string name) =>
        request.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool OptionalBool(JsonElement request, string name) =>
        request.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static int OptionalInt(JsonElement request, string name, int fallback) =>
        request.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : fallback;

    private static double OptionalDouble(JsonElement request, string name, double fallback) =>
        request.TryGetProperty(name, out var value) && value.TryGetDouble(out var number) ? number : fallback;
}
