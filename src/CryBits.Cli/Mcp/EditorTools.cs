using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CryBits.Cli.Mcp;

/// <summary>The editor tools. Their names are a public interface (ADR-084).</summary>
[McpServerToolType]
public sealed class EditorTools(Repository repository)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private EditorProcess? _editor;
    private string? _project;
    private int _pictures;

    /// <summary>Opens a project in a fresh headless editor process.</summary>
    /// <param name="path">The project folder, relative to the checkout or absolute.</param>
    /// <param name="cancellationToken">Cancels starting the editor.</param>
    /// <returns>The snapshot after the project opens.</returns>
    [McpServerTool(Name = "editor_open_project"), Description("Open a CryBits project in a headless instance of the real editor. Returns the full snapshot. Later editor tools act on this project until editor_close.")]
    public Task<string> OpenProject(
        [Description("Project folder path")] string path,
        CancellationToken cancellationToken = default) => Run(async () =>
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string full = Resolve(path);
            await CloseCoreAsync().ConfigureAwait(false);
            EditorProcess editor = await EditorProcess.StartAsync(repository, cancellationToken).ConfigureAwait(false);
            try
            {
                JsonNode result = await editor.RequestAsync(
                    new JsonObject { ["command"] = "open", ["path"] = full },
                    cancellationToken).ConfigureAwait(false);
                _editor = editor;
                _project = full;
                return FormatSnapshot(result);
            }
            catch
            {
                await editor.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    });

    /// <summary>Reads the full current snapshot.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The snapshot text.</returns>
    [McpServerTool(Name = "editor_snapshot"), Description("Return the full editor snapshot: project state, validation, and every visible semantic control with its stable name, text, value, enabled flag and rectangle.")]
    public Task<string> Snapshot(CancellationToken cancellationToken = default) => Run(async () =>
    {
        JsonNode result = await RequestAsync(new JsonObject { ["command"] = "snapshot" }, cancellationToken).ConfigureAwait(false);
        return FormatSnapshot(result);
    });

    /// <summary>Clicks a control with the mouse.</summary>
    /// <param name="name">The control name.</param>
    /// <param name="cancellationToken">Cancels the click.</param>
    /// <returns>Only what changed.</returns>
    [McpServerTool(Name = "editor_click"), Description("Click a named control in the editor, wait until it is idle, and return only what changed. Errors say not found, disabled or hidden.")]
    public Task<string> Click(
        [Description("Control name from the snapshot")] string name,
        CancellationToken cancellationToken = default) => ActAsync(
        new JsonObject { ["command"] = "click", ["name"] = name },
        cancellationToken);

    /// <summary>Types text into a control.</summary>
    /// <param name="text">The text.</param>
    /// <param name="name">The control name, or empty for the focused field.</param>
    /// <param name="commit">Whether to commit the value with Enter.</param>
    /// <param name="cancellationToken">Cancels the typing.</param>
    /// <returns>Only what changed.</returns>
    [McpServerTool(Name = "editor_type"), Description("Type text into a named control (or the focused field). Set commit=true to commit a property cell with Enter. Returns only what changed.")]
    public Task<string> Type(
        [Description("Text to type")] string text,
        [Description("Control name; empty uses the focused field")] string name = "",
        [Description("Commit the value with Enter")] bool commit = false,
        CancellationToken cancellationToken = default) => ActAsync(
        new JsonObject { ["command"] = "type", ["text"] = text, ["name"] = name, ["commit"] = commit },
        cancellationToken);

    /// <summary>Chooses an option in a combo box, list or tab control.</summary>
    /// <param name="name">The control name.</param>
    /// <param name="value">The option text or its 1-based position.</param>
    /// <param name="cancellationToken">Cancels the action.</param>
    /// <returns>Only what changed.</returns>
    [McpServerTool(Name = "editor_choose"), Description("Choose an option in a named combo box, list or tab control by its text (or 1-based position). Returns only what changed.")]
    public Task<string> Choose(
        [Description("Control name")] string name,
        [Description("Option text or 1-based position")] string value,
        CancellationToken cancellationToken = default) => ActAsync(
        new JsonObject { ["command"] = "choose", ["name"] = name, ["value"] = value },
        cancellationToken);

    /// <summary>Presses a key.</summary>
    /// <param name="key">The key name, such as Enter or Ctrl+S.</param>
    /// <param name="modifiers">Optional modifiers, such as Ctrl or Shift.</param>
    /// <param name="cancellationToken">Cancels the key.</param>
    /// <returns>Only what changed.</returns>
    [McpServerTool(Name = "editor_press_key"), Description("Press a key (Enter, Escape, Tab, F5, S, or Ctrl+S / Meta+S). Returns only what changed.")]
    public Task<string> PressKey(
        [Description("Key name, or Key with + modifiers such as Ctrl+S")] string key,
        [Description("Optional modifiers such as Ctrl, Shift, Alt, Meta")] string modifiers = "",
        CancellationToken cancellationToken = default) => ActAsync(
        new JsonObject { ["command"] = "press", ["key"] = key, ["modifiers"] = modifiers },
        cancellationToken);

    /// <summary>Scrolls a control's scroll area.</summary>
    /// <param name="name">The control name.</param>
    /// <param name="delta">Wheel steps; positive scrolls down or right.</param>
    /// <param name="horizontal">Whether to scroll horizontally.</param>
    /// <param name="cancellationToken">Cancels the scroll.</param>
    /// <returns>Only what changed.</returns>
    [McpServerTool(Name = "editor_scroll"), Description("Scroll the area around a named control. Positive delta scrolls down (or right with horizontal=true). Returns only what changed.")]
    public Task<string> Scroll(
        [Description("Control name")] string name,
        [Description("Wheel steps; positive scrolls down or right")] int delta = 1,
        [Description("Scroll horizontally")] bool horizontal = false,
        CancellationToken cancellationToken = default) => ActAsync(
        new JsonObject { ["command"] = "scroll", ["name"] = name, ["delta"] = delta, ["horizontal"] = horizontal },
        cancellationToken);

    /// <summary>Waits for a control or text to appear or disappear.</summary>
    /// <param name="name">Optional control name.</param>
    /// <param name="text">Optional text.</param>
    /// <param name="absent">Whether to wait for it to disappear.</param>
    /// <param name="seconds">How long to wait.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>Only what changed.</returns>
    [McpServerTool(Name = "editor_wait_for"), Description("Wait until a named control or some text appears (or disappears with absent=true), then return only what changed.")]
    public Task<string> WaitFor(
        [Description("Control name, optional")] string name = "",
        [Description("Text the control shows, optional")] string text = "",
        [Description("Wait for it to disappear instead")] bool absent = false,
        [Description("Seconds to wait")] double seconds = 30,
        CancellationToken cancellationToken = default) => ActAsync(
        new JsonObject { ["command"] = "wait", ["name"] = name, ["text"] = text, ["absent"] = absent, ["seconds"] = seconds },
        cancellationToken);

    /// <summary>Takes a picture of the editor window.</summary>
    /// <param name="cancellationToken">Cancels the picture.</param>
    /// <returns>The picture and its path.</returns>
    [McpServerTool(Name = "editor_picture"), Description("Capture a PNG of the headless editor window and return the picture. Look at it to check layout and cut-off controls.")]
    public Task<IEnumerable<ContentBlock>> Picture(CancellationToken cancellationToken = default) => Run(async () =>
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EditorProcess editor = Require();
            string folder = Path.Combine(repository.Root, "artifacts", "play");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, FormattableString.Invariant($"editor-{++_pictures}.png"));
            await editor.RequestAsync(
                new JsonObject { ["command"] = "picture", ["path"] = path },
                cancellationToken).ConfigureAwait(false);
            byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return (IEnumerable<ContentBlock>)
            [
                new TextContentBlock { Text = "picture: " + path },
                ImageContentBlock.FromBytes(bytes, "image/png"),
            ];
        }
        finally
        {
            _gate.Release();
        }
    });

    /// <summary>Closes the headless editor.</summary>
    /// <param name="cancellationToken">Cancels closing.</param>
    /// <returns>A short confirmation.</returns>
    [McpServerTool(Name = "editor_close"), Description("Close the headless editor process and discard unsaved changes.")]
    public Task<string> Close(CancellationToken cancellationToken = default) => Run(async () =>
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await CloseCoreAsync().ConfigureAwait(false);
            return "closed";
        }
        finally
        {
            _gate.Release();
        }
    });

    private Task<string> ActAsync(JsonObject request, CancellationToken cancellationToken) => Run(async () =>
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EditorProcess editor = Require();
            JsonNode result = await editor.RequestAsync(request, cancellationToken).ConfigureAwait(false);
            return FormatDiff(result);
        }
        finally
        {
            _gate.Release();
        }
    });

    private Task<JsonNode> RequestAsync(JsonObject request, CancellationToken cancellationToken) => Run(async () =>
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EditorProcess editor = Require();
            return await editor.RequestAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    });

    private EditorProcess Require() =>
        _editor ?? throw new InvalidOperationException("No project is open in the editor. Call editor_open_project first.");

    private async Task CloseCoreAsync()
    {
        if (_editor is not { } editor)
        {
            return;
        }

        _editor = null;
        _project = null;
        await editor.DisposeAsync().ConfigureAwait(false);
    }

    private string Resolve(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("A project folder path is required.");
        }

        string full = Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(repository.Root, path));
        return Directory.Exists(full) ? full : throw new InvalidOperationException($"Project folder '{full}' does not exist.");
    }

    private static string FormatSnapshot(JsonNode node)
    {
        var text = new StringBuilder();
        text.AppendLine(FormatState(node["state"]?.AsObject()));
        var controls = node["controls"]?.AsArray();
        if (controls is null || controls.Count == 0)
        {
            text.AppendLine("controls: (none)");
            return text.ToString();
        }

        text.AppendLine(FormattableString.Invariant($"controls ({controls.Count}):"));
        foreach (JsonNode? item in controls)
        {
            if (item is JsonObject control)
            {
                text.Append("  ").AppendLine(FormatControl(control));
            }
        }

        return text.ToString();
    }

    private static string FormatDiff(JsonNode node)
    {
        var lines = new List<string>();
        if (node["state"] is JsonObject state && state.Count > 0)
        {
            lines.Add("state: " + string.Join(", ", state.Select(pair => $"{pair.Key}={ValueText(pair.Value)}")));
        }

        foreach ((string key, string prefix) in new[] { ("added", "+ "), ("updated", "~ "), ("removed", "- ") })
        {
            if (node[key] is not JsonArray array || array.Count == 0)
            {
                continue;
            }

            lines.Add(key + ":");
            foreach (JsonNode? item in array)
            {
                if (item is JsonObject control)
                {
                    lines.Add(prefix + (key == "removed"
                        ? $"{control["name"]} [{control["kind"]}]"
                        : FormatControl(control)));
                }
            }
        }

        return lines.Count == 0 ? "(no change)" : string.Join('\n', lines);
    }

    private static string FormatState(JsonObject? state)
    {
        if (state is null)
        {
            return "state: (unknown)";
        }

        var text = new StringBuilder("state:");
        foreach (var pair in state)
        {
            if (pair.Key == "diagnostics")
            {
                continue;
            }

            text.Append(' ').Append(pair.Key).Append('=').Append(ValueText(pair.Value));
        }

        if (state["diagnostics"] is JsonArray diagnostics && diagnostics.Count > 0)
        {
            text.AppendLine().AppendLine("diagnostics:");
            foreach (JsonNode? diagnostic in diagnostics)
            {
                text.Append("  ").AppendLine(diagnostic?.ToString() ?? string.Empty);
            }
        }

        return text.ToString();
    }

    private static string FormatControl(JsonObject control)
    {
        var text = new StringBuilder();
        text.Append(control["name"]).Append(" [").Append(control["kind"]).Append(']');
        if (control["text"] is { } content && content.ToString().Length > 0)
        {
            text.Append(" \"").Append(content.ToString()!.Replace("\n", "\\n", StringComparison.Ordinal)).Append('"');
        }

        if (control["value"] is { } value && value.ToString().Length > 0)
        {
            text.Append(" = ").Append(value.ToString());
        }

        if (control["checked"]?.GetValue<bool>() == true)
        {
            text.Append(" [checked]");
        }

        if (control["enabled"]?.GetValue<bool>() == false)
        {
            text.Append(" (disabled)");
        }

        text.AppendFormat(
            CultureInfo.InvariantCulture,
            " at {0},{1} {2}x{3}",
            control["x"],
            control["y"],
            control["width"],
            control["height"]);
        return text.ToString();
    }

    private static string ValueText(JsonNode? value) =>
        value is null ? "null" : value.GetValueKind() == System.Text.Json.JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();

    private static async Task<T> Run<T>(Func<Task<T>> tool)
    {
        try
        {
            return await tool().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or InvalidDataException or TimeoutException)
        {
            throw new McpException(exception.Message);
        }
    }
}
