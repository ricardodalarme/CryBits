using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CryBits.Cli.Mcp.Editor;

/// <summary>The editor tools. Their names are a public interface (ADR-084).</summary>
/// <remarks>
/// Tool objects are created per request by the MCP server, so every open editor lives in the shared
/// <see cref="EditorSessionRegistry"/>. Calls without a project use the most recently opened one; pass
/// <c>project</c> to act on another open project.
/// </remarks>
#pragma warning disable CA1068 // MCP tool arguments keep their names, defaults and order.
[McpServerToolType]
public sealed class EditorTools
{
    private readonly EditorSessionRegistry _sessions;

    /// <summary>Creates the tools over the shared session registry.</summary>
    /// <param name="repository">The checkout that holds the editor.</param>
    /// <param name="sessions">The shared editor sessions.</param>
    public EditorTools(Repository repository, EditorSessionRegistry sessions)
    {
        _ = repository;
        _sessions = sessions;
    }

    /// <summary>Creates the tools with their own registry.</summary>
    /// <param name="repository">The checkout that holds the editor.</param>
    public EditorTools(Repository repository)
        : this(repository, new EditorSessionRegistry(repository)) { }

    /// <summary>Opens a project in a fresh headless editor process.</summary>
    /// <param name="path">The project folder, relative to the checkout or absolute.</param>
    /// <param name="cancellationToken">Cancels starting the editor.</param>
    /// <param name="discardChanges">Whether to drop unsaved changes of an editor already open on this folder.</param>
    /// <returns>The snapshot after the project opens.</returns>
    [
        McpServerTool(Name = "editor_open_project"),
        Description(
            "Open a CryBits project in a headless instance of the real editor. Returns the full snapshot. Later editor tools act on this project, or on the most recently opened one when project is omitted. Opening a folder again restarts its editor; this fails while it has unsaved changes unless discardChanges=true."
        )
    ]
    public Task<string> OpenProject(
        [Description("Project folder path")] string path,
        CancellationToken cancellationToken = default,
        [Description("Drop the unsaved changes of the editor already open on this folder")] bool discardChanges = false
    ) =>
        Run(async () =>
        {
            var result = await _sessions.OpenAsync(path, cancellationToken, discardChanges).ConfigureAwait(false);
            return FormatSnapshot(result);
        });

    /// <summary>Reads the full current snapshot.</summary>
    /// <param name="project">Optional project folder when more than one is open.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The snapshot text.</returns>
    [
        McpServerTool(Name = "editor_snapshot"),
        Description(
            "Return the full editor snapshot: project state, validation, and every visible semantic control with its stable name, text, value, enabled flag and rectangle. Pass project when more than one project is open."
        )
    ]
    public Task<string> Snapshot(
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        Run(async () =>
        {
            var result = await _sessions
                .RequestAsync(project, new JsonObject { ["command"] = "snapshot" }, cancellationToken)
                .ConfigureAwait(false);
            return FormatSnapshot(result);
        });

    /// <summary>Clicks a control with the mouse.</summary>
    /// <param name="name">The control name.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the click.</param>
    /// <param name="confirm">Whether to answer yes to the question this click makes the editor ask.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_click"),
        Description(
            "Click a named control in the editor, wait until it is idle, and return only what changed. Errors say not found, disabled or hidden. When the editor asks a question, such as overwriting outside changes or deleting a file, the call fails with the question and nothing is done; repeat it with confirm=true to answer yes. Pass project when more than one project is open."
        )
    ]
    public Task<string> Click(
        [Description("Control name from the snapshot")] string name,
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = "",
        [Description("Answer yes to the editor's question")] bool confirm = false
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "click",
                ["name"] = name,
                ["confirm"] = confirm,
            },
            project,
            cancellationToken
        );

    /// <summary>Types text into a control.</summary>
    /// <param name="text">The text.</param>
    /// <param name="name">The control name, or empty for the focused field.</param>
    /// <param name="commit">Whether to commit the value with Enter.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the typing.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_type"),
        Description(
            "Type text into a named control (or the focused field). Set commit=true to commit a property cell with Enter. Returns only what changed."
        )
    ]
    public Task<string> Type(
        [Description("Text to type")] string text,
        [Description("Control name; empty uses the focused field")] string name = "",
        [Description("Commit the value with Enter")] bool commit = false,
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "type",
                ["text"] = text,
                ["name"] = name,
                ["commit"] = commit,
            },
            project,
            cancellationToken
        );

    /// <summary>Chooses an option in a combo box, list or tab control.</summary>
    /// <param name="name">The control name.</param>
    /// <param name="value">The option text or its 1-based position.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the action.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_choose"),
        Description(
            "Choose an option in a named combo box, list or tab control by its text (or 1-based position). Returns only what changed."
        )
    ]
    public Task<string> Choose(
        [Description("Control name")] string name,
        [Description("Option text or 1-based position")] string value,
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "choose",
                ["name"] = name,
                ["value"] = value,
            },
            project,
            cancellationToken
        );

    /// <summary>Presses a key.</summary>
    /// <param name="key">The key name, such as Enter or Ctrl+S.</param>
    /// <param name="modifiers">Optional modifiers, such as Ctrl or Shift.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the key.</param>
    /// <param name="confirm">Whether to answer yes to the question this key makes the editor ask.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_press_key"),
        Description(
            "Press a key (Enter, Escape, Tab, F5, S, or Ctrl+S / Meta+S). A question from the editor fails the call unless confirm=true. Returns only what changed."
        )
    ]
    public Task<string> PressKey(
        [Description("Key name, or Key with + modifiers such as Ctrl+S")] string key,
        [Description("Optional modifiers such as Ctrl, Shift, Alt, Meta")] string modifiers = "",
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = "",
        [Description("Answer yes to the editor's question")] bool confirm = false
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "press",
                ["key"] = key,
                ["modifiers"] = modifiers,
                ["confirm"] = confirm,
            },
            project,
            cancellationToken
        );

    /// <summary>Scrolls a control's scroll area.</summary>
    /// <param name="name">The control name.</param>
    /// <param name="delta">Wheel steps; positive scrolls down or right.</param>
    /// <param name="horizontal">Whether to scroll horizontally.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the scroll.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_scroll"),
        Description(
            "Scroll the area around a named control. Positive delta scrolls down (or right with horizontal=true). Returns only what changed."
        )
    ]
    public Task<string> Scroll(
        [Description("Control name")] string name,
        [Description("Wheel steps; positive scrolls down or right")] int delta = 1,
        [Description("Scroll horizontally")] bool horizontal = false,
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "scroll",
                ["name"] = name,
                ["delta"] = delta,
                ["horizontal"] = horizontal,
            },
            project,
            cancellationToken
        );

    /// <summary>Waits for a control or text to appear or disappear.</summary>
    /// <param name="name">Optional control name.</param>
    /// <param name="text">Optional text.</param>
    /// <param name="absent">Whether to wait for it to disappear.</param>
    /// <param name="seconds">How long to wait.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_wait_for"),
        Description(
            "Wait until a named control or some text appears (or disappears with absent=true), then return only what changed."
        )
    ]
    public Task<string> WaitFor(
        [Description("Control name, optional")] string name = "",
        [Description("Text the control shows, optional")] string text = "",
        [Description("Wait for it to disappear instead")] bool absent = false,
        [Description("Seconds to wait")] double seconds = 30,
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "wait",
                ["name"] = name,
                ["text"] = text,
                ["absent"] = absent,
                ["seconds"] = seconds,
            },
            project,
            cancellationToken
        );

    /// <summary>Takes a picture of the editor window.</summary>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the picture.</param>
    /// <returns>The picture and its path.</returns>
    [
        McpServerTool(Name = "editor_picture"),
        Description(
            "Capture a PNG of the headless editor window and return the picture. Look at it to check layout and cut-off controls."
        )
    ]
    public Task<IEnumerable<ContentBlock>> Picture(
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        Run(async () =>
        {
            var path = _sessions.NextPicturePath();
            await _sessions
                .RequestAsync(project, new JsonObject { ["command"] = "picture", ["path"] = path }, cancellationToken)
                .ConfigureAwait(false);
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return (IEnumerable<ContentBlock>)
                [new TextContentBlock { Text = "picture: " + path }, ImageContentBlock.FromBytes(bytes, "image/png")];
        });

    /// <summary>Connects to the user's already-open desktop editor window after they agree.</summary>
    /// <param name="path">The project folder, relative to the checkout or absolute.</param>
    /// <param name="client">The assistant name shown in the confirmation prompt and activity bar.</param>
    /// <param name="cancellationToken">Cancels connecting.</param>
    /// <returns>The snapshot after attaching.</returns>
    [
        McpServerTool(Name = "editor_attach"),
        Description(
            "Connect to an open CryBits Editor window for a project after the user agrees. Later editor tools drive that open window live so the game maker can watch changes appear, stop the assistant at any time, or undo all grouped changes in one step."
        )
    ]
    public Task<string> Attach(
        [Description("Project folder path open in the editor")] string path,
        [Description("Assistant name shown in the editor prompt and status bar")] string client = "AI assistant",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var result = await _sessions.AttachAsync(path, client, cancellationToken).ConfigureAwait(false);
            return FormatSnapshot(result);
        });

    /// <summary>Starts a named single-step undo group in the editor.</summary>
    /// <param name="label">What the assistant is doing, shown in the editor activity bar.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A short confirmation.</returns>
    [
        McpServerTool(Name = "editor_begin_group"),
        Description(
            "Start a single-step undo group in the editor and show the label in the assistant activity bar. Every edit until editor_end_group (or disconnect) is undone in one Undo."
        )
    ]
    public Task<string> BeginGroup(
        [Description("Short description of the task, shown to the game maker")] string label = "Working",
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        Run(async () =>
        {
            await _sessions
                .RequestAsync(
                    project,
                    new JsonObject { ["command"] = "begin_group", ["label"] = label },
                    cancellationToken
                )
                .ConfigureAwait(false);
            return $"undo group started: {label}";
        });

    /// <summary>Ends the current single-step undo group in the editor.</summary>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A short confirmation.</returns>
    [McpServerTool(Name = "editor_end_group"), Description("Close the current single-step undo group in the editor.")]
    public Task<string> EndGroup(
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        Run(async () =>
        {
            await _sessions
                .RequestAsync(project, new JsonObject { ["command"] = "end_group" }, cancellationToken)
                .ConfigureAwait(false);
            return "undo group ended";
        });

    /// <summary>Creates a new map in the open editor and selects it.</summary>
    /// <param name="name">The map name.</param>
    /// <param name="width">The map width in tiles.</param>
    /// <param name="height">The map height in tiles.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_create_map"),
        Description(
            "Create a new map in the open editor and open it immediately so the game maker sees it appear. Grouped into the active undo step."
        )
    ]
    public Task<string> CreateMap(
        [Description("Name of the new map, for example Cave")] string name,
        [Description("Map width in tiles")] int width = 20,
        [Description("Map height in tiles")] int height = 15,
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "create_map",
                ["name"] = name,
                ["width"] = width,
                ["height"] = height,
            },
            project,
            cancellationToken
        );

    /// <summary>Paints a rectangle of tiles on the currently open map in the editor.</summary>
    /// <param name="x">Starting tile X.</param>
    /// <param name="y">Starting tile Y.</param>
    /// <param name="width">Width in tiles.</param>
    /// <param name="height">Height in tiles.</param>
    /// <param name="sourceX">Tileset source X.</param>
    /// <param name="sourceY">Tileset source Y.</param>
    /// <param name="layer">Layer name; the first ground layer when empty.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_paint_tiles"),
        Description(
            "Paint a rectangle of tiles on the currently open map in the editor so the game maker watches it appear. Grouped into the active undo step."
        )
    ]
    public Task<string> PaintTiles(
        [Description("Starting tile X")] int x,
        [Description("Starting tile Y")] int y,
        [Description("Rectangle width in tiles")] int width,
        [Description("Rectangle height in tiles")] int height,
        [Description("Left edge of the tile in the tileset image, in pixels")] int sourceX = 0,
        [Description("Top edge of the tile in the tileset image, in pixels")] int sourceY = 0,
        [Description("Layer name; empty paints the first ground layer")] string layer = "",
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "paint_tiles",
                ["x"] = x,
                ["y"] = y,
                ["width"] = width,
                ["height"] = height,
                ["sourceX"] = sourceX,
                ["sourceY"] = sourceY,
                ["layer"] = layer,
            },
            project,
            cancellationToken
        );

    /// <summary>Adds a tile layer to the open map.</summary>
    /// <param name="name">The layer name.</param>
    /// <param name="kind">ground or fringe.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_add_layer"),
        Description("Add a tile layer to the map open in the editor. Ground is drawn below characters, fringe above.")
    ]
    public Task<string> AddLayer(
        [Description("Layer name; empty for a free one")] string name = "",
        [Description("ground or fringe")] string kind = "ground",
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "add_layer",
                ["name"] = name,
                ["kind"] = kind,
            },
            project,
            cancellationToken
        );

    /// <summary>Renames a layer of the open map, switches its kind or moves it.</summary>
    /// <param name="layer">The current name.</param>
    /// <param name="name">The new name, or empty.</param>
    /// <param name="kind">ground, fringe or empty.</param>
    /// <param name="move">up, down or empty.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_change_layer"),
        Description(
            "Rename a layer of the map open in the editor, switch it between ground and fringe, or move it one step among the layers of its kind."
        )
    ]
    public Task<string> ChangeLayer(
        [Description("Current layer name")] string layer,
        [Description("New name, or empty to keep it")] string name = "",
        [Description("ground or fringe, or empty to keep it")] string kind = "",
        [Description("up or down, or empty to stay")] string move = "",
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) =>
        ActAsync(
            new JsonObject
            {
                ["command"] = "change_layer",
                ["layer"] = layer,
                ["name"] = name,
                ["kind"] = kind,
                ["move"] = move,
            },
            project,
            cancellationToken
        );

    /// <summary>Deletes a layer of the open map with its tiles.</summary>
    /// <param name="layer">The layer name.</param>
    /// <param name="project">Optional project folder.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Only what changed.</returns>
    [
        McpServerTool(Name = "editor_remove_layer"),
        Description("Delete a layer of the map open in the editor and everything painted on it.")
    ]
    public Task<string> RemoveLayer(
        [Description("Layer name")] string layer,
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to target")] string project = ""
    ) => ActAsync(new JsonObject { ["command"] = "remove_layer", ["layer"] = layer }, project, cancellationToken);

    /// <summary>Closes the headless editor or disconnects from an attached live editor.</summary>
    /// <param name="project">Optional project folder; empty closes every open editor.</param>
    /// <param name="cancellationToken">Cancels closing.</param>
    /// <returns>A short confirmation.</returns>
    [
        McpServerTool(Name = "editor_close"),
        Description(
            "Close the headless editor process and discard unsaved changes. Pass project to close one project, or omit it to close every open editor."
        )
    ]
    public Task<string> Close(
        CancellationToken cancellationToken = default,
        [Description("Optional project folder to close; empty closes all")] string project = ""
    ) =>
        Run(async () =>
        {
            await _sessions.CloseAsync(project, cancellationToken).ConfigureAwait(false);
            return "closed";
        });

    private Task<string> ActAsync(JsonObject request, string project, CancellationToken cancellationToken) =>
        Run(async () =>
        {
            var result = await _sessions.RequestAsync(project, request, cancellationToken).ConfigureAwait(false);
            return FormatDiff(result);
        });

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
        foreach (var item in controls)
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

        foreach ((var key, var prefix) in new[] { ("added", "+ "), ("updated", "~ "), ("removed", "- ") })
        {
            if (node[key] is not JsonArray array || array.Count == 0)
            {
                continue;
            }

            lines.Add(key + ":");
            foreach (var item in array)
            {
                if (item is JsonObject control)
                {
                    lines.Add(
                        prefix + (key == "removed" ? $"{control["name"]} [{control["kind"]}]" : FormatControl(control))
                    );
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
            foreach (var diagnostic in diagnostics)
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
            text.Append(" \"").Append(content.ToString().Replace("\n", "\\n", StringComparison.Ordinal)).Append('"');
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
            control["height"]
        );
        return text.ToString();
    }

    private static string ValueText(JsonNode? value) =>
        value is null ? "null"
        : value.GetValueKind() == System.Text.Json.JsonValueKind.String ? value.GetValue<string>()
        : value.ToJsonString();

    private static async Task<T> Run<T>(Func<Task<T>> tool)
    {
        try
        {
            return await tool().ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception is InvalidOperationException or IOException or InvalidDataException or TimeoutException)
        {
            throw new McpException(exception.Message);
        }
    }
}
#pragma warning restore CA1068
