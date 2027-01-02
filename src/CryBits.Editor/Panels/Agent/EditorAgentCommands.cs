using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Content.Maps;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Panels.Agent;

/// <summary>
/// The editor agent's command switch, shared by the headless editor process and the live bridge.
/// </summary>
/// <remarks>
/// Every command runs on the Avalonia UI thread. The handler keeps the last snapshot so an action replies
/// with only what changed; a question the editor asks fails the call unless the request says
/// <c>confirm</c>.
/// </remarks>
internal sealed class EditorAgentCommands
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly EditorAgent _agent;
    private readonly EditorViewModel _editor;
    private readonly EditorAgentDialogs _dialogs;
    private readonly Action<string>? _activity;
    private readonly bool _allowOpen;
    private EditorSnapshot? _last;

    /// <summary>Creates the command handler over a driven editor.</summary>
    /// <param name="agent">The agent that clicks and types in the window.</param>
    /// <param name="editor">The editor view model.</param>
    /// <param name="dialogs">The non-blocking dialogs the agent answers.</param>
    /// <param name="activity">Receives what the live assistant is doing, or <see langword="null"/> for none.</param>
    /// <param name="allowOpen">Whether the <c>open</c> command is allowed.</param>
    internal EditorAgentCommands(
        EditorAgent agent,
        EditorViewModel editor,
        EditorAgentDialogs dialogs,
        Action<string>? activity = null,
        bool allowOpen = false
    )
    {
        _agent = agent;
        _editor = editor;
        _dialogs = dialogs;
        _activity = activity;
        _allowOpen = allowOpen;
    }

    /// <summary>Remembers the initial snapshot so the next action diffs against it, then serializes it.</summary>
    /// <param name="snapshot">The initial snapshot taken on connect.</param>
    /// <returns>The serialized snapshot node.</returns>
    internal JsonNode SerializeInitial(EditorSnapshot snapshot)
    {
        _last = snapshot;
        return Serialize(snapshot);
    }

    /// <summary>Runs one command and returns the result to send back.</summary>
    /// <param name="command">The command name.</param>
    /// <param name="request">The request object.</param>
    /// <param name="ct">Cancels the action.</param>
    /// <returns>The result node.</returns>
    internal async Task<JsonNode> ExecuteAsync(string command, JsonElement request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        switch (command)
        {
            case "open" when _allowOpen:
            {
                var path = OptionalString(request, "path")
                    ?? throw new InvalidOperationException("open_project: a path is required.");
                var snapshot = await _agent.OpenAsync(path, ct).ConfigureAwait(true);
                _last = snapshot;
                return Serialize(snapshot);
            }
            case "snapshot":
            {
                Activity("Reading editor state");
                var snapshot = await _agent.SnapshotAsync(ct).ConfigureAwait(true);
                _last = snapshot;
                return Serialize(snapshot);
            }
            case "click":
            {
                var name = OptionalString(request, "name")
                    ?? throw new InvalidOperationException("click: a control name is required.");
                Activity($"Clicking '{name}'");
                return await AskingAsync(request, () => _agent.ClickAsync(name, ct), ct).ConfigureAwait(true);
            }
            case "type":
            {
                var text = OptionalString(request, "text") ?? string.Empty;
                var name = OptionalString(request, "name");
                var commit = OptionalBool(request, "commit");
                Activity(string.IsNullOrWhiteSpace(name) ? "Typing in editor" : $"Typing in '{name}'");
                var snapshot = await _agent.TypeAsync(text, name, commit, ct).ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "choose":
            {
                var name = OptionalString(request, "name")
                    ?? throw new InvalidOperationException("choose: a control name is required.");
                var value = OptionalString(request, "value")
                    ?? throw new InvalidOperationException("choose: a value is required.");
                Activity($"Choosing '{value}' in '{name}'");
                var snapshot = await _agent.ChooseAsync(name, value, ct).ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "press":
            {
                var key = OptionalString(request, "key")
                    ?? throw new InvalidOperationException("press_key: a key is required.");
                Activity($"Pressing {key}");
                return await AskingAsync(
                        request,
                        () => _agent.PressAsync(key, OptionalString(request, "modifiers"), ct),
                        ct
                    )
                    .ConfigureAwait(true);
            }
            case "scroll":
            {
                var name = OptionalString(request, "name")
                    ?? throw new InvalidOperationException("scroll: a control name is required.");
                var delta = OptionalInt(request, "delta");
                var horizontal = OptionalBool(request, "horizontal");
                Activity($"Scrolling '{name}'");
                var snapshot = await _agent.ScrollAsync(name, delta, horizontal, ct).ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "wait":
            {
                var seconds = OptionalDouble(request, "seconds", 30);
                Activity("Waiting for editor");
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
            case "begin_group":
            {
                var label = OptionalString(request, "label") ?? "Working";
                Workspace.Assistant.BeginUndoGroup(label);
                return new JsonObject { ["grouped"] = true, ["label"] = label };
            }
            case "end_group":
            {
                Workspace.Assistant.EndUndoGroup();
                return new JsonObject { ["grouped"] = false };
            }
            case "create_map":
            {
                var name = OptionalString(request, "name")
                    ?? throw new InvalidOperationException("create_map: a map name is required.");
                var width = OptionalInt(request, "width", 20);
                var height = OptionalInt(request, "height", 15);
                Activity($"Creating map '{name}' ({width}x{height})");
                var snapshot = await _agent.CreateMapAsync(name, width, height, ct).ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "paint_tiles":
            {
                var x = OptionalInt(request, "x", 0);
                var y = OptionalInt(request, "y", 0);
                var width = Math.Max(1, OptionalInt(request, "width", 1));
                var height = Math.Max(1, OptionalInt(request, "height", 1));
                var sourceX = OptionalInt(request, "sourceX", 0);
                var sourceY = OptionalInt(request, "sourceY", 0);
                var layer = OptionalString(request, "layer") ?? string.Empty;
                Activity(FormattableString.Invariant($"Painting {width}x{height} tiles at ({x}, {y})"));
                var snapshot = await _agent
                    .PaintTilesAsync(x, y, width, height, sourceX, sourceY, layer, ct)
                    .ConfigureAwait(true);
                return Diff(_last, snapshot);
            }
            case "add_layer":
            {
                var name = OptionalString(request, "name") ?? string.Empty;
                var kind = LayerKind(request) ?? MapLayerKind.Ground;
                Activity($"Adding layer '{name}'");
                return Diff(_last, await _agent.AddLayerAsync(name, kind, ct).ConfigureAwait(true));
            }
            case "change_layer":
            {
                var layer = OptionalString(request, "layer")
                    ?? throw new InvalidOperationException("change_layer: a layer name is required.");
                var move = OptionalString(request, "move");
                bool? up = move?.ToLowerInvariant() switch
                {
                    null or "" => null,
                    "up" => true,
                    "down" => false,
                    _ => throw new InvalidOperationException("change_layer: 'move' is up or down."),
                };
                Activity($"Changing layer '{layer}'");
                var name = OptionalString(request, "name") ?? string.Empty;
                var changed = await _agent
                    .ChangeLayerAsync(layer, name, LayerKind(request), up, ct)
                    .ConfigureAwait(true);
                return Diff(_last, changed);
            }
            case "remove_layer":
            {
                var layer = OptionalString(request, "layer")
                    ?? throw new InvalidOperationException("remove_layer: a layer name is required.");
                Activity($"Removing layer '{layer}'");
                return Diff(_last, await _agent.RemoveLayerAsync(layer, ct).ConfigureAwait(true));
            }
            default:
                throw new InvalidOperationException($"Unknown editor command '{command}'.");
        }
    }

    /// <summary>Serializes a snapshot for the initial reply of a connection.</summary>
    /// <param name="snapshot">The snapshot.</param>
    /// <returns>The JSON node.</returns>
    internal static JsonNode Serialize(EditorSnapshot snapshot) =>
        JsonSerializer.SerializeToNode(snapshot, Json) ?? new JsonObject();

    private static MapLayerKind? LayerKind(JsonElement request) =>
        OptionalString(request, "kind")?.ToLowerInvariant() switch
        {
            null or "" => null,
            "ground" => MapLayerKind.Ground,
            "fringe" => MapLayerKind.Fringe,
            _ => throw new InvalidOperationException("A layer kind is ground or fringe."),
        };

    private ShellViewModel Workspace =>
        _editor.Workspace ?? throw new InvalidOperationException("No project is open. Use editor_open_project.");

    private void Activity(string activity) => _activity?.Invoke(activity);

    /// <summary>Runs an action that may ask a question, and fails when it was answered "no".</summary>
    private async Task<JsonNode> AskingAsync(
        JsonElement request,
        Func<Task<EditorSnapshot>> action,
        CancellationToken ct
    )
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

        ct.ThrowIfCancellationRequested();
        JsonNode diff = Diff(_last, snapshot);
        if (_dialogs.Incomplete is { } form)
        {
            throw new InvalidOperationException(
                $"Not done. \"{form}\" still needs input, so it was cancelled. Repeat the call without confirm, then fill it in and accept it."
            );
        }

        return _dialogs.Refused is { } question
            ? throw new InvalidOperationException(
                $"Not done. The editor asks \"{question}\" To answer yes, repeat the call with confirm=true."
            )
            : diff;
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

    internal static string? OptionalString(JsonElement request, string name) =>
        request.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static bool OptionalBool(JsonElement request, string name) =>
        request.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    internal static int OptionalInt(JsonElement request, string name) =>
        request.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;

    internal static int OptionalInt(JsonElement request, string name, int fallback) =>
        request.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : fallback;

    internal static double OptionalDouble(JsonElement request, string name, double fallback) =>
        request.TryGetProperty(name, out var value) && value.TryGetDouble(out var number) ? number : fallback;
}
