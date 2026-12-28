using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Headless;
using Avalonia.Threading;
using CryBits.Editor.Composition;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Agent;

/// <summary>
/// The headless editor process: a private JSON-lines pipe on standard input and output (ADR-084).
/// </summary>
/// <remarks>
/// Standard output carries only replies prefixed with <c>@editor </c>; every other line goes to standard
/// error. One process serves one project, so two agents can work at the same time on different projects.
/// </remarks>
public static class EditorAgentHost
{
    private const string ReplyPrefix = "@editor ";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Runs the editor agent until its input closes or it receives <c>close</c>.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(string[] args)
    {
        var replies = Console.Out;
        Console.SetOut(Console.Error);
        var session = HeadlessUnitTestSession.StartNew(
            typeof(EditorHeadlessEntryPoint),
            AvaloniaTestIsolationLevel.PerAssembly
        );
        HostState? state = null;
        try
        {
            state = await session.Dispatch(CreateState, CancellationToken.None).ConfigureAwait(false);
            while (true)
            {
                var line = await Console.In.ReadLineAsync().ConfigureAwait(false);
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
                    Write(
                        replies,
                        new JsonObject { ["ok"] = false, ["error"] = "Invalid JSON request: " + exception.Message }
                    );
                    continue;
                }

                using (request)
                {
                    try
                    {
                        var command = request.RootElement.TryGetProperty("command", out var commandElement)
                            ? commandElement.GetString() ?? string.Empty
                            : string.Empty;
                        if (string.Equals(command, "picture", StringComparison.Ordinal))
                        {
                            var path = request.RootElement.TryGetProperty("path", out var pathElement)
                                ? pathElement.GetString() ?? string.Empty
                                : string.Empty;
                            if (string.IsNullOrWhiteSpace(path))
                            {
                                throw new InvalidOperationException("picture: a path is required.");
                            }

                            var bytes = await session
                                .Dispatch(() => state.Agent.Picture(), CancellationToken.None)
                                .ConfigureAwait(false);
                            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                            await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(false);
                            Write(
                                replies,
                                new JsonObject
                                {
                                    ["ok"] = true,
                                    ["result"] = new JsonObject { ["path"] = Path.GetFullPath(path) },
                                }
                            );
                            continue;
                        }

                        if (string.Equals(command, "close", StringComparison.Ordinal))
                        {
                            Write(
                                replies,
                                new JsonObject
                                {
                                    ["ok"] = true,
                                    ["result"] = new JsonObject { ["closed"] = true },
                                }
                            );
                            break;
                        }

                        var result = await session
                            .Dispatch(() => state.ExecuteAsync(command, request.RootElement), CancellationToken.None)
                            .ConfigureAwait(false);
                        Write(replies, new JsonObject { ["ok"] = true, ["result"] = result });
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
                        Write(replies, new JsonObject { ["ok"] = false, ["error"] = exception.Message });
                    }
                }
            }
        }
        finally
        {
            if (state is not null)
            {
                await session.Dispatch(state.Dispose, CancellationToken.None).ConfigureAwait(false);
            }

            await replies.FlushAsync().ConfigureAwait(false);
        }

        return 0;
    }

    private static HostState CreateState()
    {
        var dialogs = new EditorAgentDialogs();
        var options = new EditorShellOptions
        {
            RecentProjectsFile = null,
            ValidationDebounce = TimeSpan.FromMilliseconds(50),
        };
        var provider = EditorComposition.Build(options, dialogs);
        var shell = provider.GetRequiredService<ShellViewModel>();
        var window = provider.GetRequiredService<ShellWindow>();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        return new HostState(provider, window, shell, dialogs, new EditorAgent(window, shell, dialogs));
    }

    private static void Write(TextWriter output, JsonNode reply)
    {
        output.WriteLine(ReplyPrefix + reply.ToJsonString());
        output.Flush();
    }

    private sealed class HostState : IDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly ShellWindow _window;
        private readonly ShellViewModel _shell;
        private readonly EditorAgentDialogs _dialogs;
        private EditorSnapshot? _last;

        public HostState(
            ServiceProvider provider,
            ShellWindow window,
            ShellViewModel shell,
            EditorAgentDialogs dialogs,
            EditorAgent agent
        )
        {
            _provider = provider;
            _window = window;
            _shell = shell;
            _dialogs = dialogs;
            Agent = agent;
        }

        public EditorAgent Agent { get; }

        public async Task<JsonNode> ExecuteAsync(string command, JsonElement request)
        {
            // Nothing activates a headless window, so each command looks for itself.
            if (command != "open")
            {
                await _shell.ReloadIfChangedOutsideAsync().ConfigureAwait(true);
            }

            switch (command)
            {
                case "open":
                {
                    var path = OptionalString(request, "path")
                        ?? throw new InvalidOperationException("open_project: a path is required.");
                    var snapshot = await Agent.OpenAsync(path).ConfigureAwait(true);
                    _last = snapshot;
                    return Serialize(snapshot);
                }
                case "snapshot":
                {
                    var snapshot = await Agent.SnapshotAsync().ConfigureAwait(true);
                    _last = snapshot;
                    return Serialize(snapshot);
                }
                case "click":
                {
                    var name = OptionalString(request, "name")
                        ?? throw new InvalidOperationException("click: a control name is required.");
                    return await AskingAsync(request, () => Agent.ClickAsync(name)).ConfigureAwait(true);
                }
                case "type":
                {
                    var text = OptionalString(request, "text") ?? string.Empty;
                    var name = OptionalString(request, "name");
                    var commit = OptionalBool(request, "commit");
                    var snapshot = await Agent.TypeAsync(text, name, commit).ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
                case "choose":
                {
                    var snapshot = await Agent
                        .ChooseAsync(
                            OptionalString(request, "name")
                                ?? throw new InvalidOperationException("choose: a control name is required."),
                            OptionalString(request, "value")
                                ?? throw new InvalidOperationException("choose: a value is required.")
                        )
                        .ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
                case "press":
                {
                    var key = OptionalString(request, "key")
                        ?? throw new InvalidOperationException("press_key: a key is required.");
                    return await AskingAsync(request, () => Agent.PressAsync(key, OptionalString(request, "modifiers")))
                        .ConfigureAwait(true);
                }
                case "scroll":
                {
                    var delta = OptionalInt(request, "delta");
                    var horizontal = OptionalBool(request, "horizontal");
                    var snapshot = await Agent
                        .ScrollAsync(
                            OptionalString(request, "name")
                                ?? throw new InvalidOperationException("scroll: a control name is required."),
                            delta,
                            horizontal
                        )
                        .ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
                case "wait":
                {
                    var seconds = OptionalDouble(request, "seconds", 30);
                    var snapshot = await Agent
                        .WaitForAsync(
                            OptionalString(request, "name"),
                            OptionalString(request, "text"),
                            OptionalBool(request, "absent"),
                            seconds
                        )
                        .ConfigureAwait(true);
                    return Diff(_last, snapshot);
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
                    var width = OptionalInt(request, "width");
                    var height = OptionalInt(request, "height");
                    var snapshot = await Agent
                        .CreateMapAsync(name, width > 0 ? width : 20, height > 0 ? height : 15)
                        .ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
                case "paint_tiles":
                {
                    var snapshot = await Agent
                        .PaintTilesAsync(
                            OptionalInt(request, "x"),
                            OptionalInt(request, "y"),
                            Math.Max(1, OptionalInt(request, "width")),
                            Math.Max(1, OptionalInt(request, "height")),
                            OptionalInt(request, "sourceX"),
                            OptionalInt(request, "sourceY"),
                            OptionalInt(request, "layer")
                        )
                        .ConfigureAwait(true);
                    return Diff(_last, snapshot);
                }
                default:
                    throw new InvalidOperationException($"Unknown editor command '{command}'.");
            }
        }

        /// <summary>Runs an action that may ask a question, and fails when it was answered "no".</summary>
        private async Task<JsonNode> AskingAsync(JsonElement request, Func<Task<EditorSnapshot>> action)
        {
            _dialogs.Clear();
            _dialogs.ConfirmNext = OptionalBool(request, "confirm");
            EditorSnapshot snapshot;
            try
            {
                snapshot = await action().ConfigureAwait(true);
            }
            finally
            {
                _dialogs.ConfirmNext = false;
            }

            JsonNode diff = Diff(_last, snapshot);
            return _dialogs.Refused is { } question
                ? throw new InvalidOperationException(
                    $"Not done. The editor asks \"{question}\" To answer yes, repeat the call with confirm=true."
                )
                : diff;
        }

        public void Dispose()
        {
            try
            {
                _window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            catch (InvalidOperationException) { }

            _provider.Dispose();
            _ = _shell;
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

        private static int OptionalInt(JsonElement request, string name) =>
            request.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;

        private static double OptionalDouble(JsonElement request, string name, double fallback) =>
            request.TryGetProperty(name, out var value) && value.TryGetDouble(out var number) ? number : fallback;
    }
}
