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

    private readonly ShellWindow _window;
    private readonly ShellViewModel _shell;
    private readonly EditorAgent _agent;
    private readonly string _project;
    private readonly string _pipeName;
    private readonly string _token;
    private readonly string _descriptorPath;
    private readonly CancellationTokenSource _lifetime = new();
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

        _window = window;
        _shell = shell;
        _project = CanonicalProjectPath(project);
        _agent = new EditorAgent(window, shell, new EditorAgentDialogs(), headless);
        // Keep the pipe name short so macOS Unix domain socket paths stay under the 104-byte sun_path limit.
        _pipeName = "cb-" + Guid.NewGuid().ToString("N")[..12];
        _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        _descriptorPath = DescriptorPath(_project);

        var initial = CreateServer();
        WriteDescriptor();
        _ = Task.Run(() => AcceptLoopAsync(initial, _lifetime.Token));
    }

    /// <summary>The local pipe name this bridge listens on.</summary>
    public string PipeName => _pipeName;

    /// <summary>The discovery descriptor path written for this open project.</summary>
    public string DescriptorFile => _descriptorPath;

    /// <summary>The folder where open editors advertise live assistant endpoints.</summary>
    public static string BridgeDirectory()
    {
        string? custom = Environment.GetEnvironmentVariable("CRYBITS_EDITOR_BRIDGE_DIR");
        return string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(Path.GetTempPath(), "crybits-live-editors")
            : custom;
    }

    /// <summary>Returns the descriptor file path for one project folder.</summary>
    /// <param name="project">The project folder path.</param>
    /// <returns>The absolute descriptor path.</returns>
    public static string DescriptorPath(string project)
    {
        string canonical = CanonicalProjectPath(project);
        string key = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? canonical.ToLowerInvariant()
            : canonical;
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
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
            catch (ObjectDisposedException)
            {
            }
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
        catch (ObjectDisposedException)
        {
        }

        _lifetime.Dispose();
        DeleteDescriptor();
    }

    private NamedPipeServerStream CreateServer() =>
        new(
            _pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task AcceptLoopAsync(NamedPipeServerStream? first, CancellationToken ct)
    {
        NamedPipeServerStream? server = first;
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
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true)
            {
                AutoFlush = true,
            };

            string? helloLine = await reader.ReadLineAsync(connectionCts.Token).ConfigureAwait(false);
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
                await WriteReplyAsync(writer, new JsonObject { ["ok"] = false, ["error"] = "Invalid JSON: " + exception.Message }, connectionCts.Token).ConfigureAwait(false);
                return;
            }

            using (hello)
            {
                string command = OptionalString(hello.RootElement, "command") ?? string.Empty;
                string token = OptionalString(hello.RootElement, "token") ?? string.Empty;
                string client = OptionalString(hello.RootElement, "client") is { Length: > 0 } name ? name : "AI assistant";

                if (!string.Equals(command, "connect", StringComparison.Ordinal)
                    || !CryptographicOperations.FixedTimeEquals(
                        Encoding.UTF8.GetBytes(token),
                        Encoding.UTF8.GetBytes(_token)))
                {
                    await WriteReplyAsync(
                        writer,
                        new JsonObject { ["ok"] = false, ["error"] = "Unauthorized assistant connection." },
                        connectionCts.Token).ConfigureAwait(false);
                    return;
                }

                bool allowed = await Dispatcher.UIThread.InvokeAsync(
                    () => _shell.RequestAssistantConsentAsync(client, connectionCts.Token)).ConfigureAwait(false);
                if (!allowed)
                {
                    await WriteReplyAsync(
                        writer,
                        new JsonObject { ["ok"] = false, ["error"] = "The user declined the AI assistant connection." },
                        connectionCts.Token).ConfigureAwait(false);
                    return;
                }

                connected = true;
                EditorSnapshot initial = await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _shell.OnAssistantConnected(client);
                    return _agent.SnapshotAsync(connectionCts.Token);
                }).ConfigureAwait(false);
                _last = initial;
                await WriteReplyAsync(
                    writer,
                    new JsonObject { ["ok"] = true, ["result"] = Serialize(initial) },
                    connectionCts.Token).ConfigureAwait(false);
            }

            while (!connectionCts.Token.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(connectionCts.Token).ConfigureAwait(false);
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
                    await WriteReplyAsync(writer, new JsonObject { ["ok"] = false, ["error"] = "Invalid JSON request: " + exception.Message }, connectionCts.Token).ConfigureAwait(false);
                    continue;
                }

                using (request)
                {
                    string command = OptionalString(request.RootElement, "command") ?? string.Empty;
                    if (string.Equals(command, "disconnect", StringComparison.Ordinal)
                        || string.Equals(command, "close", StringComparison.Ordinal))
                    {
                        await WriteReplyAsync(
                            writer,
                            new JsonObject { ["ok"] = true, ["result"] = new JsonObject { ["disconnected"] = true } },
                            connectionCts.Token).ConfigureAwait(false);
                        break;
                    }

                    try
                    {
                        if (string.Equals(command, "picture", StringComparison.Ordinal))
                        {
                            string path = OptionalString(request.RootElement, "path")
                                ?? throw new InvalidOperationException("picture: a path is required.");
                            byte[] bytes = await Dispatcher.UIThread.InvokeAsync(() =>
                            {
                                _shell.SetAssistantActivity("Taking a picture of the editor");
                                return _agent.Picture();
                            }).GetTask().ConfigureAwait(false);
                            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                            await File.WriteAllBytesAsync(path, bytes, connectionCts.Token).ConfigureAwait(false);
                            await WriteReplyAsync(
                                writer,
                                new JsonObject { ["ok"] = true, ["result"] = new JsonObject { ["path"] = Path.GetFullPath(path) } },
                                connectionCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        JsonNode result = await Dispatcher.UIThread.InvokeAsync(
                            () => ExecuteOnUiThreadAsync(command, request.RootElement, connectionCts.Token)).ConfigureAwait(false);
                        await WriteReplyAsync(
                            writer,
                            new JsonObject { ["ok"] = true, ["result"] = result },
                            connectionCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (connectionCts.IsCancellationRequested)
                    {
                        await TryWriteReplyAsync(
                            writer,
                            new JsonObject { ["ok"] = false, ["error"] = "Stopped by the user." }).ConfigureAwait(false);
                        break;
                    }
                    catch (Exception exception) when (exception is InvalidOperationException
                        or TimeoutException
                        or IOException
                        or UnauthorizedAccessException
                        or ArgumentException)
                    {
                        await WriteReplyAsync(
                            writer,
                            new JsonObject { ["ok"] = false, ["error"] = exception.Message },
                            connectionCts.Token).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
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
                    EditorSnapshot snapshot = await _agent.SnapshotAsync(ct).ConfigureAwait(true);
                    _last = snapshot;
                    return Serialize(snapshot);
                }
            case "begin_group":
                {
                    string label = OptionalString(request, "label") ?? "Working";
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
                    string name = OptionalString(request, "name")
                        ?? throw new InvalidOperationException("create_map: a map name is required.");
                    int width = OptionalInt(request, "width", 20);
                    int height = OptionalInt(request, "height", 15);
                    _shell.SetAssistantActivity($"Creating map '{name}' ({width}x{height})");
                    EditorSnapshot snapshot = await _agent.CreateMapAsync(name, width, height, ct).ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
            case "paint_tiles":
                {
                    int x = OptionalInt(request, "x", 0);
                    int y = OptionalInt(request, "y", 0);
                    int width = OptionalInt(request, "width", 1);
                    int height = OptionalInt(request, "height", 1);
                    int sourceX = OptionalInt(request, "sourceX", 0);
                    int sourceY = OptionalInt(request, "sourceY", 0);
                    int layer = OptionalInt(request, "layer", 0);
                    _shell.SetAssistantActivity(FormattableString.Invariant($"Painting {width}x{height} tiles at ({x}, {y})"));
                    EditorSnapshot snapshot = await _agent.PaintTilesAsync(x, y, width, height, sourceX, sourceY, layer, ct).ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
            case "click":
                {
                    string name = OptionalString(request, "name")
                        ?? throw new InvalidOperationException("click: a control name is required.");
                    _shell.SetAssistantActivity($"Clicking '{name}'");
                    EditorSnapshot snapshot = await _agent.ClickAsync(name, ct).ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
            case "type":
                {
                    string text = OptionalString(request, "text") ?? string.Empty;
                    string? name = OptionalString(request, "name");
                    bool commit = OptionalBool(request, "commit");
                    _shell.SetAssistantActivity(string.IsNullOrWhiteSpace(name) ? "Typing in editor" : $"Typing in '{name}'");
                    EditorSnapshot snapshot = await _agent.TypeAsync(text, name, commit, ct).ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
            case "choose":
                {
                    string name = OptionalString(request, "name")
                        ?? throw new InvalidOperationException("choose: a control name is required.");
                    string value = OptionalString(request, "value")
                        ?? throw new InvalidOperationException("choose: a value is required.");
                    _shell.SetAssistantActivity($"Choosing '{value}' in '{name}'");
                    EditorSnapshot snapshot = await _agent.ChooseAsync(name, value, ct).ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
            case "press":
                {
                    string key = OptionalString(request, "key")
                        ?? throw new InvalidOperationException("press_key: a key is required.");
                    _shell.SetAssistantActivity($"Pressing {key}");
                    EditorSnapshot snapshot = await _agent.PressAsync(key, OptionalString(request, "modifiers"), ct).ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
            case "scroll":
                {
                    string name = OptionalString(request, "name")
                        ?? throw new InvalidOperationException("scroll: a control name is required.");
                    int delta = OptionalInt(request, "delta", 0);
                    bool horizontal = OptionalBool(request, "horizontal");
                    _shell.SetAssistantActivity($"Scrolling '{name}'");
                    EditorSnapshot snapshot = await _agent.ScrollAsync(name, delta, horizontal, ct).ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
            case "wait":
                {
                    double seconds = OptionalDouble(request, "seconds", 30);
                    _shell.SetAssistantActivity("Waiting for editor");
                    EditorSnapshot snapshot = await _agent.WaitForAsync(
                        OptionalString(request, "name"),
                        OptionalString(request, "text"),
                        OptionalBool(request, "absent"),
                        seconds,
                        ct).ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
            default:
                throw new InvalidOperationException($"Unknown editor command '{command}'.");
        }
    }

    private void WriteDescriptor()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_descriptorPath)!);
        var node = new JsonObject
        {
            ["pipe"] = _pipeName,
            ["project"] = _project,
            ["pid"] = Environment.ProcessId,
            ["token"] = _token,
        };
        File.WriteAllText(_descriptorPath, node.ToJsonString());
    }

    private void DeleteDescriptor()
    {
        try
        {
            if (File.Exists(_descriptorPath))
            {
                File.Delete(_descriptorPath);
            }
        }
        catch (IOException)
        {
        }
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
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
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

        JsonObject newState = JsonSerializer.SerializeToNode(current.State, Json)!.AsObject();
        JsonObject oldState = JsonSerializer.SerializeToNode(previous.State, Json)!.AsObject();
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

        Dictionary<string, EditorControl> oldControls = previous.Controls.ToDictionary(static c => c.Name, StringComparer.Ordinal);
        Dictionary<string, EditorControl> newControls = current.Controls.ToDictionary(static c => c.Name, StringComparer.Ordinal);
        var added = new JsonArray();
        foreach (EditorControl control in current.Controls.Where(control => !oldControls.ContainsKey(control.Name)))
        {
            added.Add(JsonSerializer.SerializeToNode(control, Json));
        }

        var removed = new JsonArray();
        foreach (EditorControl control in previous.Controls.Where(control => !newControls.ContainsKey(control.Name)))
        {
            removed.Add(new JsonObject { ["name"] = control.Name, ["kind"] = control.Kind });
        }

        var updated = new JsonArray();
        foreach (EditorControl control in current.Controls)
        {
            if (oldControls.TryGetValue(control.Name, out EditorControl? before) && !before.Equals(control))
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
        request.TryGetProperty(name, out var value) && value.TryGetInt32(out int number) ? number : fallback;

    private static double OptionalDouble(JsonElement request, string name, double fallback) =>
        request.TryGetProperty(name, out var value) && value.TryGetDouble(out double number) ? number : fallback;
}
