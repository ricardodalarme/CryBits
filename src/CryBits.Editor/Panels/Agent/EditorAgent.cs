using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Controls;
using Nox.Avalonia;
using Nox.Avalonia.Timeline;

namespace CryBits.Editor.Panels.Agent;

/// <summary>
/// Drives one real editor window, off screen, through named controls for an agent.
/// </summary>
/// <remarks>
/// Every method runs on the Avalonia UI thread. Controls are named from their automation name, their
/// explicit name, or their visible list label, and a persistent control keeps its name across calls.
/// Only visible controls with meaning are listed; layout parts, template borders and hidden windows are
/// left out. After every action the agent waits until the editor is idle before capturing the result.
/// </remarks>
public sealed class EditorAgent
{
    private readonly ShellWindow _window;
    private readonly EditorViewModel _editor;
    private readonly EditorAgentDialogs _dialogs;
    private readonly bool _headless;
    private readonly EditorAgentControls _controls;
    private readonly EditorAgentCapture _capture;

    /// <summary>Creates the agent over a shown shell window.</summary>
    /// <param name="window">The editor shell window.</param>
    /// <param name="editor">Its editor view model.</param>
    /// <param name="dialogs">The non-blocking dialogs.</param>
    /// <param name="headless">Whether the window runs on the Avalonia headless platform.</param>
    public EditorAgent(ShellWindow window, EditorViewModel editor, EditorAgentDialogs dialogs, bool headless = true)
    {
        _window = window;
        _editor = editor;
        _dialogs = dialogs;
        _headless = headless;
        _controls = new EditorAgentControls(window);
        _capture = new EditorAgentCapture(window, editor, _controls);
    }

    /// <summary>Opens a project folder in the editor and returns the snapshot after it settles.</summary>
    /// <param name="path">The project folder.</param>
    /// <param name="ct">Cancels the open.</param>
    /// <returns>The full snapshot.</returns>
    public async Task<EditorSnapshot> OpenAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("open: a project path is required.");
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Directory.Exists(full))
        {
            throw new InvalidOperationException($"not found: the project folder '{full}' does not exist.");
        }

        _dialogs.Clear();
        var opened = await _editor.OpenProjectAsync(full, ct).ConfigureAwait(true);
        await WaitIdleAsync(ct).ConfigureAwait(true);
        if (!opened)
        {
            throw new InvalidOperationException(
                _editor.Start.Error ?? $"cannot open project '{full}': {_editor.Workspace?.StatusMessage}"
            );
        }

        if (_dialogs.LastError is { } error)
        {
            throw new InvalidOperationException(error);
        }

        return Capture();
    }

    /// <summary>Waits until the editor is idle and captures the full current snapshot.</summary>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The snapshot.</returns>
    public async Task<EditorSnapshot> SnapshotAsync(CancellationToken ct = default)
    {
        await WaitIdleAsync(ct).ConfigureAwait(true);
        return Capture();
    }

    /// <summary>Clicks a named control.</summary>
    /// <param name="name">The control name from the snapshot.</param>
    /// <param name="ct">Cancels the action.</param>
    /// <returns>The snapshot after the click.</returns>
    public async Task<EditorSnapshot> ClickAsync(string name, CancellationToken ct = default)
    {
        var control = _controls.Resolve(name);
        // The click may rebuild the list, and its rows are then reused for other entries.
        var clicked = (control as ListBoxItem)?.DataContext;
        if (_headless)
        {
            var point = _controls.Center(control, name);
            _window.MouseMove(point, RawInputModifiers.None);
            _window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
            _window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        }
        else if (control is ToggleButton toggle)
        {
            toggle.IsChecked = !(toggle.IsChecked ?? false);
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (toggle.Command?.CanExecute(toggle.CommandParameter) == true)
            {
                toggle.Command.Execute(toggle.CommandParameter);
            }
        }
        else if (control is TimelineClipView clip)
        {
            clip.Focus();
        }
        else if (control is RuleActionButton action)
        {
            // Nox moves and removes rows in OnClick, which only a real click reaches.
            ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(action)).Invoke();
        }
        else if (control is Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (button.Command?.CanExecute(button.CommandParameter) == true)
            {
                button.Command.Execute(button.CommandParameter);
            }
        }

        if (
            control is ListBoxItem item
            && !item.IsSelected
            && Equals(item.DataContext, clicked)
            && item.GetVisualAncestors().OfType<ListBox>().FirstOrDefault() is { } list
        )
        {
            list.SelectedItem = clicked;
        }
        else if (
            control is TabItem tab
            && !tab.IsSelected
            && tab.GetVisualAncestors().OfType<TabControl>().FirstOrDefault() is { } tabs
        )
        {
            tabs.SelectedItem = tab;
        }

        await WaitIdleAsync(ct).ConfigureAwait(true);
        return Capture();
    }

    /// <summary>Types text into a control or the focused field.</summary>
    /// <param name="text">The text to type.</param>
    /// <param name="name">The control name, or empty for the focused field.</param>
    /// <param name="commit">Whether Enter is pressed after typing to commit the value.</param>
    /// <param name="ct">Cancels the action.</param>
    /// <returns>The snapshot after typing.</returns>
    public async Task<EditorSnapshot> TypeAsync(string text, string? name, bool commit, CancellationToken ct = default)
    {
        var control = string.IsNullOrWhiteSpace(name)
            ? _window.FocusManager?.GetFocusedElement() as Control
                ?? throw new InvalidOperationException(
                    "not focused: no field is focused and no control name was given."
                )
            : _controls.Resolve(name);
        var label = string.IsNullOrWhiteSpace(name) ? EditorAgentControls.KindOf(control) : name;

        var editable = control switch
        {
            TextBox box => box,
            NumericUpDown number => number.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(),
            _ => null,
        } ?? throw new InvalidOperationException($"not editable: '{label}' does not accept typed text.");
        if (editable.IsReadOnly)
        {
            throw new InvalidOperationException($"not editable: '{label}' is read only.");
        }

        editable.Focus();
        editable.SelectAll();
        if (_headless)
        {
            _window.KeyTextInput(text);
        }

        if (!string.Equals(editable.Text, text, StringComparison.Ordinal))
        {
            // Headless platforms do not always route a text input event after Focus(); set the field's
            // own text so the same bound value receives it.
            editable.Text = text;
        }

        if (commit)
        {
            if (control is NumericUpDown number)
            {
                if (number is WholeNumberField { IsRejected: true })
                {
                    // A person presses Enter and reads why it was refused. Leaving the field would
                    // put the old number back.
                    editable.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                }
                else
                {
                    if (
                        decimal.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                        && number.Value != parsed
                    )
                    {
                        number.Value = parsed;
                    }

                    number.RaiseEvent(
                        new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = editable }
                    );
                }
            }
            else if (control is TextBox box)
            {
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                // Many fields take their value when they are left, as a person leaves them for the next one.
                box.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = box });
            }
        }

        await WaitIdleAsync(ct).ConfigureAwait(true);
        return Capture();
    }

    /// <summary>Chooses an option in a combo box, list or tab control.</summary>
    /// <param name="name">The control name.</param>
    /// <param name="value">The option text, or its 1-based position.</param>
    /// <param name="ct">Cancels the action.</param>
    /// <returns>The snapshot after choosing.</returns>
    public async Task<EditorSnapshot> ChooseAsync(string name, string value, CancellationToken ct = default)
    {
        var control = _controls.Resolve(name);
        EditorAgentChooser.Choose(control, value, name);

        await WaitIdleAsync(ct).ConfigureAwait(true);
        return Capture();
    }

    /// <summary>Presses a keyboard key, with optional modifiers.</summary>
    /// <param name="key">The key name, such as <c>Enter</c>, or <c>Ctrl+S</c>.</param>
    /// <param name="modifiers">Optional modifiers, such as <c>Ctrl</c> or <c>Shift</c>.</param>
    /// <param name="ct">Cancels the action.</param>
    /// <returns>The snapshot after the key.</returns>
    public async Task<EditorSnapshot> PressAsync(string key, string? modifiers = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException("press_key: a key is required.");
        }

        EditorAgentKeys.ParseKey(key, modifiers ?? string.Empty, out var parsed, out var raw);
        if (_headless)
        {
            _window.KeyPress(parsed, raw, PhysicalKey.None, null);
            _window.KeyRelease(parsed, raw, PhysicalKey.None, null);
        }
        else
        {
            var keyModifiers = EditorAgentKeys.ToKeyModifiers(raw);
            var target = _window.FocusManager?.GetFocusedElement() as InputElement ?? _window;
            target.RaiseEvent(
                new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = parsed,
                    KeyModifiers = keyModifiers,
                }
            );
            target.RaiseEvent(
                new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyUpEvent,
                    Key = parsed,
                    KeyModifiers = keyModifiers,
                }
            );
        }

        await WaitIdleAsync(ct).ConfigureAwait(true);
        return Capture();
    }

    /// <summary>Scrolls the scroll area around a control.</summary>
    /// <param name="name">The control name.</param>
    /// <param name="delta">How many wheel steps; positive scrolls down or right.</param>
    /// <param name="horizontal">Whether to scroll horizontally.</param>
    /// <param name="ct">Cancels the action.</param>
    /// <returns>The snapshot after scrolling.</returns>
    public async Task<EditorSnapshot> ScrollAsync(
        string name,
        int delta,
        bool horizontal,
        CancellationToken ct = default
    )
    {
        var control = _controls.Resolve(name);
        var viewer =
            control as ScrollViewer
            ?? control.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault()
            ?? control.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()
            ?? throw new InvalidOperationException($"not scrollable: '{name}' has no scroll area.");
        if (_headless)
        {
            var point = _controls.Center(viewer, name);
            var wheel = horizontal ? new Vector(-delta * 40, 0) : new Vector(0, -delta * 40);
            _window.MouseMove(point, RawInputModifiers.None);
            _window.MouseWheel(point, wheel, RawInputModifiers.None);
        }
        else
        {
            var offset = viewer.Offset;
            viewer.Offset = horizontal
                ? new Vector(Math.Max(0, offset.X + (delta * 40)), offset.Y)
                : new Vector(offset.X, Math.Max(0, offset.Y + (delta * 40)));
        }

        await WaitIdleAsync(ct).ConfigureAwait(true);
        return Capture();
    }

    /// <summary>Waits until a control or its text appears or disappears.</summary>
    /// <param name="name">A control name, or empty for any control.</param>
    /// <param name="text">Text the control shows, or empty for any.</param>
    /// <param name="absent">Whether to wait for the condition to become false instead.</param>
    /// <param name="seconds">How long to wait.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The snapshot when the condition holds.</returns>
    public async Task<EditorSnapshot> WaitForAsync(
        string? name,
        string? text,
        bool absent,
        double seconds,
        CancellationToken ct = default
    )
    {
        if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException("wait_for: give a control name or text.");
        }

        var waited = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            Pump();
            var snapshot = Capture();
            var holds = Holds(snapshot, name, text);
            if (holds != absent)
            {
                return snapshot;
            }

            if (waited.Elapsed.TotalSeconds >= seconds)
            {
                var what =
                    string.IsNullOrWhiteSpace(name) ? $"text '{text}'"
                    : string.IsNullOrWhiteSpace(text) ? $"control '{name}'"
                    : $"'{name}' to show '{text}'";
                throw new TimeoutException(
                    FormattableString.Invariant(
                        $"wait timed out after {seconds:0.#}s waiting for {what} to be {(absent ? "absent" : "present")}."
                    )
                );
            }

            await Task.Delay(50, ct).ConfigureAwait(true);
        }
    }

    /// <summary>Creates a new map in the open editor and selects it so the user sees it immediately.</summary>
    /// <param name="name">The map name.</param>
    /// <param name="width">The map width in tiles.</param>
    /// <param name="height">The map height in tiles.</param>
    /// <param name="ct">Cancels waiting for idle.</param>
    /// <returns>The snapshot after the map is created.</returns>
    public async Task<EditorSnapshot> CreateMapAsync(string name, int width, int height, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("create_map: a map name is required.");
        }

        var shell = Workspace;
        var maps = shell.MapModule;
        shell.SelectedModule = maps;
        maps.Explorer.NewMapName = name.Trim();
        maps.Explorer.NewMapWidth = width;
        maps.Explorer.NewMapHeight = height;
        if (!maps.Explorer.CreateMap())
        {
            throw new InvalidOperationException(maps.Status);
        }

        await WaitIdleAsync(ct).ConfigureAwait(true);
        return Capture();
    }

    /// <summary>Paints a rectangle of tiles on the currently open map.</summary>
    /// <param name="x">The starting tile X coordinate.</param>
    /// <param name="y">The starting tile Y coordinate.</param>
    /// <param name="width">How many tiles wide.</param>
    /// <param name="height">How many tiles tall.</param>
    /// <param name="sourceX">The tileset source X coordinate.</param>
    /// <param name="sourceY">The tileset source Y coordinate.</param>
    /// <param name="layer">The layer name; the first ground layer when empty.</param>
    /// <param name="ct">Cancels waiting for idle.</param>
    /// <returns>The snapshot after painting.</returns>
    public async Task<EditorSnapshot> PaintTilesAsync(
        int x,
        int y,
        int width,
        int height,
        int sourceX = 0,
        int sourceY = 0,
        string layer = "",
        CancellationToken ct = default
    )
    {
        if (width <= 0 || height <= 0)
        {
            throw new InvalidOperationException("paint_tiles: width and height must be positive.");
        }

        var shell = Workspace;
        var maps = shell.MapModule;
        shell.SelectedModule = maps;
        if (maps.Brush.Entries.Count == 0)
        {
            throw new InvalidOperationException("paint_tiles: the map has no tileset palette.");
        }

        if (maps.Brush.SelectedIndex < 0)
        {
            maps.Brush.SelectedIndex = 0;
        }

        maps.ActiveLayer = string.IsNullOrWhiteSpace(layer)
            ? maps.Draft.Map!.Definition.Layers.First(found => found.Kind == MapLayerKind.Ground).Id
            : RequireLayer(maps, layer).Id;

        maps.Brush.SourceX = sourceX;
        maps.Brush.SourceY = sourceY;
        var painted = false;
        for (var ty = y; ty < y + height; ty++)
        {
            for (var tx = x; tx < x + width; tx++)
            {
                if (maps.Tiles.Paint(new TilePosition(tx, ty), continueStroke: painted))
                {
                    painted = true;
                }
            }
        }

        await WaitIdleAsync(ct).ConfigureAwait(true);
        return Capture();
    }

    /// <summary>Adds a layer to the open map.</summary>
    /// <param name="name">Its name; a free one when empty.</param>
    /// <param name="kind">Whether it is drawn below or above characters.</param>
    /// <param name="ct">Cancels waiting for idle.</param>
    /// <returns>The snapshot after the change.</returns>
    public Task<EditorSnapshot> AddLayerAsync(string name, MapLayerKind kind, CancellationToken ct = default) =>
        ChangeLayersAsync(maps => maps.Layers.Add(kind, string.IsNullOrWhiteSpace(name) ? null : name), ct);

    /// <summary>Renames a layer of the open map, switches its kind or moves it among the layers of its kind.</summary>
    /// <param name="layer">The current name.</param>
    /// <param name="newName">The new name, or empty to keep it.</param>
    /// <param name="kind">The new kind, or <see langword="null"/> to keep it.</param>
    /// <param name="moveUp">Moves one step up or down, or <see langword="null"/> to stay.</param>
    /// <param name="ct">Cancels waiting for idle.</param>
    /// <returns>The snapshot after the change.</returns>
    public Task<EditorSnapshot> ChangeLayerAsync(
        string layer,
        string newName,
        MapLayerKind? kind,
        bool? moveUp,
        CancellationToken ct = default
    ) =>
        ChangeLayersAsync(
            maps =>
            {
                var id = RequireLayer(maps, layer).Id;
                maps.ActiveLayer = id;
                return maps.Layers.Update(string.IsNullOrWhiteSpace(newName) ? null : newName, kind, moveUp);
            },
            ct
        );

    /// <summary>Deletes a layer of the open map with its tiles.</summary>
    /// <param name="layer">The layer name.</param>
    /// <param name="ct">Cancels waiting for idle.</param>
    /// <returns>The snapshot after the change.</returns>
    public Task<EditorSnapshot> RemoveLayerAsync(string layer, CancellationToken ct = default) =>
        ChangeLayersAsync(
            maps =>
            {
                maps.ActiveLayer = RequireLayer(maps, layer).Id;
                return maps.Layers.Delete();
            },
            ct
        );

    private async Task<EditorSnapshot> ChangeLayersAsync(Func<MapEditorViewModel, bool> change, CancellationToken ct)
    {
        var shell = Workspace;
        var maps = shell.MapModule;
        shell.SelectedModule = maps;
        if (!change(maps))
        {
            throw new InvalidOperationException(maps.Status);
        }

        await WaitIdleAsync(ct).ConfigureAwait(true);
        return Capture();
    }

    private static MapLayer RequireLayer(MapEditorViewModel maps, string name) =>
        maps.Layers.Find(name)
        ?? throw new InvalidOperationException(
            $"The open map has no layer named '{name}'. Layers: {string.Join(", ", maps.Draft.Map?.Definition.DrawOrder().Select(static layer => layer.Name) ?? [])}."
        );

    /// <summary>Captures the current snapshot without waiting.</summary>
    /// <returns>The snapshot.</returns>
    public EditorSnapshot Capture() => _capture.Capture();

    /// <summary>Captures the rendered editor window as a PNG.</summary>
    /// <returns>The PNG bytes.</returns>
    public byte[] Picture()
    {
        Pump();
        if (_headless)
        {
            var frame = _window.CaptureRenderedFrame()
                ?? throw new InvalidOperationException("the editor has not rendered a frame yet.");
            using var stream = new MemoryStream();
            frame.Save(stream, new PngBitmapEncoderOptions());
            return stream.ToArray();
        }

        var width = Math.Max(1, (int)Math.Ceiling(_window.Bounds.Width));
        var height = Math.Max(1, (int)Math.Ceiling(_window.Bounds.Height));
        using var target = new RenderTargetBitmap(new PixelSize(width, height));
        target.Render(_window);
        using var output = new MemoryStream();
        target.Save(output, new PngBitmapEncoderOptions());
        return output.ToArray();
    }

    private async Task WaitIdleAsync(CancellationToken ct)
    {
        Pump();
        var quiet = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            Pump();
            if (!_editor.IsBusy && _editor.Workspace is not { IsBusy: true } and not { Checking.IsValidating: true })
            {
                quiet += 25;
                if (quiet >= 100)
                {
                    break;
                }
            }
            else
            {
                quiet = 0;
            }

            await Task.Delay(25, ct).ConfigureAwait(true);
        }

        Pump();
    }

    private ShellViewModel Workspace =>
        _editor.Workspace ?? throw new InvalidOperationException("No project is open. Use editor_open_project.");

    private void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        _window.UpdateLayout();
        if (_headless)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static bool Holds(EditorSnapshot snapshot, string? name, string? text)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            var control = snapshot.Controls.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, name, StringComparison.Ordinal)
            );
            if (control is null)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            return Contains(control.Text, text) || Contains(control.Value, text);
        }

        return snapshot.Controls.Any(control => Contains(control.Text, text) || Contains(control.Value, text));
    }

    private static bool Contains(string? value, string? text) =>
        value is not null && text is not null && value.Contains(text, StringComparison.OrdinalIgnoreCase);
}
