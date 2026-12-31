using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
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
using CryBits.Core.Math;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Panels.Start;
using CryBits.Editor.Ui.Controls;
using CryBits.Editor.Ui.Dialogs;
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
    private readonly Dictionary<Control, string> _names = [];
    private readonly Dictionary<string, Control> _byName = [with(StringComparer.Ordinal)];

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
        var control = Resolve(name);
        // The click may rebuild the list, and its rows are then reused for other entries.
        var clicked = (control as ListBoxItem)?.DataContext;
        if (_headless)
        {
            var point = Center(control, name);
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
            : Resolve(name);
        var label = string.IsNullOrWhiteSpace(name) ? KindOf(control) : name;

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
        var control = Resolve(name);
        switch (control)
        {
            case ComboBox combo:
            {
                var item = FindOption(Options(combo.ItemsSource, combo.Items), value, name);
                combo.SelectedItem = item;
                combo.IsDropDownOpen = false;
                break;
            }
            case ListBox list:
            {
                var item = FindOption(Options(list.ItemsSource, list.Items), value, name);
                list.SelectedItem = item;
                break;
            }
            case TabControl tabs:
            {
                var tab = tabs
                    .Items.OfType<TabItem>()
                    .FirstOrDefault(candidate =>
                        string.Equals(Header(candidate), value, StringComparison.OrdinalIgnoreCase)
                    );
                if (tab is null)
                {
                    var headers = string.Join(", ", tabs.Items.OfType<TabItem>().Select(Header));
                    throw new InvalidOperationException(
                        $"not found: '{value}' is not a tab of '{name}'. Tabs: {headers}."
                    );
                }

                tabs.SelectedItem = tab;
                break;
            }
            default:
                throw new InvalidOperationException($"not a chooser: '{name}' is a {KindOf(control)}.");
        }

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

        ParseKey(key, modifiers ?? string.Empty, out var parsed, out var raw);
        if (_headless)
        {
            _window.KeyPress(parsed, raw, PhysicalKey.None, null);
            _window.KeyRelease(parsed, raw, PhysicalKey.None, null);
        }
        else
        {
            var keyModifiers = ToKeyModifiers(raw);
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
        var control = Resolve(name);
        var viewer =
            control as ScrollViewer
            ?? control.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault()
            ?? control.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()
            ?? throw new InvalidOperationException($"not scrollable: '{name}' has no scroll area.");
        if (_headless)
        {
            var point = Center(viewer, name);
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
    /// <param name="layer">The layer index.</param>
    /// <param name="ct">Cancels waiting for idle.</param>
    /// <returns>The snapshot after painting.</returns>
    public async Task<EditorSnapshot> PaintTilesAsync(
        int x,
        int y,
        int width,
        int height,
        int sourceX = 0,
        int sourceY = 0,
        int layer = 0,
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

        if (layer >= 0 && layer < maps.LayerNames.Count)
        {
            maps.ActiveLayerIndex = layer;
        }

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

    /// <summary>Captures the current snapshot without waiting.</summary>
    /// <returns>The snapshot.</returns>
    public EditorSnapshot Capture()
    {
        RefreshNames();
        var controls = new List<EditorControl>();
        foreach (var control in _window.GetVisualDescendants().OfType<Control>())
        {
            if (!_names.TryGetValue(control, out var name) || !IsCandidate(control))
            {
                continue;
            }

            if (!control.IsEffectivelyVisible || control.Bounds.Width <= 0 || control.Bounds.Height <= 0)
            {
                continue;
            }

            if (control is TextBlock text && string.IsNullOrWhiteSpace(text.Text))
            {
                continue;
            }

            var origin = control.TranslatePoint(default, _window) ?? default;
            var shownText = ShownText(control);
            var value = ShownValue(control);
            if (
                shownText is null
                && value is null
                && control
                    is not (
                        Button
                        or CheckBox
                        or RadioButton
                        or ToggleButton
                        or TextBox
                        or NumericUpDown
                        or ComboBox
                        or ListBox
                        or ListBoxItem
                        or TabItem
                        or TabControl
                        or TimelineClipView
                    )
            )
            {
                continue;
            }

            controls.Add(
                new EditorControl(
                    name,
                    KindOf(control),
                    shownText,
                    value,
                    control.IsEffectivelyEnabled,
                    (int)Math.Round(origin.X),
                    (int)Math.Round(origin.Y),
                    (int)Math.Round(control.Bounds.Width),
                    (int)Math.Round(control.Bounds.Height),
                    control is ToggleButton toggle ? toggle.IsChecked : null
                )
            );
        }

        var state = _editor.Workspace is { } shell
            ? new EditorState(
                shell.Projects.ProjectPath,
                shell.SelectedModule?.Id,
                shell.Checking.WorkspaceTitle,
                shell.StatusMessage,
                shell.Checking.IsDirty,
                shell.Checking.DirtySummary,
                shell.Checking.ValidationSummary,
                shell.Checking.ErrorCount,
                shell.Checking.WarningCount,
                shell.IsBusy,
                shell.Checking.IsValidating,
                [.. shell.Checking.Diagnostics.Take(30).Select(static d => $"{d.Severity} {d.Code}: {d.Message}")]
            )
            : new EditorState(
                null,
                null,
                "Start screen",
                _editor.Start.Error ?? "No project is open.",
                false,
                string.Empty,
                string.Empty,
                0,
                0,
                _editor.IsBusy,
                false,
                []
            );
        return new EditorSnapshot(state, controls);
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

    private void RefreshNames()
    {
        var present = new HashSet<Control>();
        var ordered = new List<Control>();
        foreach (var control in _window.GetVisualDescendants().OfType<Control>())
        {
            if (!IsCandidate(control))
            {
                continue;
            }

            present.Add(control);
            ordered.Add(control);
        }

        foreach (var gone in _names.Keys.Where(control => !present.Contains(control)).ToArray())
        {
            if (_names.Remove(gone, out var name) && name is not null)
            {
                _byName.Remove(name);
            }
        }

        // Recycled list containers follow the item they now show; other controls keep their name.
        foreach (var control in ordered)
        {
            // A dialog's footer buttons are reused by the next dialog, under other words.
            if (
                !_names.TryGetValue(control, out var current)
                || (
                    control is not (ListBoxItem or TabItem)
                    && control.Name?.StartsWith("PART_", StringComparison.Ordinal) != true
                    // A button reused for another row says so in its automation name.
                    && string.IsNullOrWhiteSpace(AutomationProperties.GetName(control))
                )
            )
            {
                continue;
            }

            var next = BaseName(control);
            if (
                string.IsNullOrWhiteSpace(next)
                || string.Equals(next, current, StringComparison.Ordinal)
                || current.StartsWith(next + "#", StringComparison.Ordinal)
            )
            {
                continue;
            }

            _byName.Remove(current);
            _names.Remove(control);
        }

        var used = new HashSet<string>(_names.Values, StringComparer.Ordinal);
        foreach (var control in ordered)
        {
            if (_names.ContainsKey(control))
            {
                continue;
            }

            var baseName = BaseName(control);
            if (string.IsNullOrWhiteSpace(baseName))
            {
                baseName = KindOf(control);
            }

            var name = baseName;
            for (var suffix = 2; used.Contains(name); suffix++)
            {
                name = FormattableString.Invariant($"{baseName}#{suffix}");
            }

            used.Add(name);
            _names[control] = name;
            _byName[name] = control;
        }
    }

    private static bool IsCandidate(Control control)
    {
        if (control is RepeatButton or ScrollBar or Thumb or GridSplitter)
        {
            return false;
        }

        if (
            control
            is not (
                Button
                or CheckBox
                or RadioButton
                or ToggleButton
                or TextBox
                or NumericUpDown
                or ComboBox
                or ListBox
                or ListBoxItem
                or TabControl
                or TabItem
                or TextBlock
                or ReferencePickerControl
                or TimelineClipView
            )
        )
        {
            return false;
        }

        if ((control is TextBox || control is TextBlock) && HasAncestor<NumericUpDown>(control))
        {
            return false;
        }

        if ((control is TextBox || control is Button || control is TextBlock) && HasAncestor<ComboBox>(control))
        {
            return false;
        }

        if (control is Button && HasAncestor<ScrollBar>(control))
        {
            return false;
        }

        if (
            control is TextBlock
            && (
                HasControlAncestor<Button>(control)
                || HasControlAncestor<TabItem>(control)
                || HasControlAncestor<ListBoxItem>(control)
                || HasControlAncestor<CheckBox>(control)
                || HasControlAncestor<RadioButton>(control)
            )
        )
        {
            return false;
        }

        return true;
    }

    private static bool HasAncestor<T>(Control control)
        where T : Control => control.GetVisualAncestors().OfType<T>().Any();

    private static bool HasControlAncestor<T>(Control control)
        where T : Control
    {
        foreach (var ancestor in control.GetVisualAncestors())
        {
            if (ancestor is T)
            {
                return true;
            }

            if (ancestor is UserControl or Window)
            {
                break;
            }
        }

        return false;
    }

    private static string BaseName(Control control)
    {
        var automation = AutomationProperties.GetName(control);
        if (!string.IsNullOrWhiteSpace(automation))
        {
            return automation.Trim();
        }

        if (!string.IsNullOrWhiteSpace(control.Name) && !control.Name.StartsWith("PART_", StringComparison.Ordinal))
        {
            return control.Name;
        }

        return control switch
        {
            // A dialog's footer buttons are template parts, known by what they say.
            Button { Name: { } part, Content: string text } when part.StartsWith("PART_", StringComparison.Ordinal) =>
                text,
            Button { Content: string text } => text,
            TabItem tab => Header(tab),
            ListBoxItem { DataContext: RecentProjectRow row } => row.AutomationName,
            ListBoxItem item => string.IsNullOrWhiteSpace(FirstText(item))
                ? DataLabel(item.DataContext)
                : FirstText(item),
            _ => DataLabel(control.DataContext) is { Length: > 0 } label
            && control is not TextBlock
            && control is not TabControl
                ? label
                : string.Empty,
        };
    }

    private static string KindOf(Control control) =>
        control switch
        {
            CheckBox => "CheckBox",
            RadioButton => "RadioButton",
            ToggleButton => "ToggleButton",
            Button => "Button",
            NumericUpDown => "NumericUpDown",
            TextBox => "TextBox",
            ComboBox => "ComboBox",
            ListBoxItem => "ListBoxItem",
            ListBox => "ListBox",
            TabItem => "TabItem",
            TabControl => "TabControl",
            TextBlock => "TextBlock",
            ReferencePickerControl => "ReferencePicker",
            TimelineClipView => "Clip",
            _ => control.GetType().Name,
        };

    private static string Header(TabItem tab) => tab.Header?.ToString() ?? string.Empty;

    private static string FirstText(Control control) =>
        control
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(static block => block.IsVisible)
            .Select(static block => block.Text)
            .FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value))
        ?? string.Empty;

    private static string DataLabel(object? data) =>
        data switch
        {
            null => string.Empty,
            DefinitionListEntry entry => entry.Label,
            EditorModuleViewModel module => module.Title,
            MapPaletteEntry entry => entry.DisplayText,
            PickerItem item => item.Name,
            RecentProjectRow row => row.AutomationName,
            string text => text,
            ContentControl { Content: string content } => content,
            Control control => FirstText(control),
            _ => data.ToString() ?? string.Empty,
        };

    private static string? ShownText(Control control) =>
        control switch
        {
            TextBlock block => block.Text,
            TabItem tab => Header(tab),
            ListBoxItem item => string.IsNullOrWhiteSpace(FirstText(item))
                ? DataLabel(item.DataContext)
                : FirstText(item),
            ContentControl { Content: Control } content when content is Button or CheckBox => FirstText(content)
                is { Length: > 0 } shown
                ? shown
                : null,
            CheckBox box => box.Content?.ToString(),
            Button button => button.Content?.ToString(),
            _ => null,
        };

    private static string? ShownValue(Control control) =>
        control switch
        {
            TextBox box => box.Text,
            // What is shown, which for a number with a unit is not what is stored.
            WholeNumberField { Unit: { } unit } number => number.Text + " " + unit,
            NumericUpDown number => number.Value?.ToString(CultureInfo.InvariantCulture) ?? number.Text,
            ComboBox combo => DataLabel(combo.SelectedItem) is { Length: > 0 } chosen ? chosen : combo.Text,
            ListBox list => DataLabel(list.SelectedItem),
            _ => null,
        };

    private Control Resolve(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("not found: a control name is required.");
        }

        if (RefreshNames_Contains(name) is { } found)
        {
            if (!found.IsEffectivelyVisible)
            {
                throw new InvalidOperationException($"hidden: '{name}' is not visible.");
            }

            if (!found.IsEffectivelyEnabled)
            {
                throw new InvalidOperationException($"disabled: '{name}' cannot be used.");
            }

            return found;
        }

        throw new InvalidOperationException($"not found: no control named '{name}'.");
    }

    private Control? RefreshNames_Contains(string name)
    {
        RefreshNames();
        return _byName.TryGetValue(name, out var control) ? control : null;
    }

    private Point Center(Control control, string name)
    {
        // The middle is translated, not added to the corner: a control in a zoomed canvas is drawn smaller.
        var middle = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        if (control.TranslatePoint(middle, _window) is not { } point)
        {
            throw new InvalidOperationException($"hidden: '{name}' is not in the window.");
        }

        if (point.X < 0 || point.Y < 0 || point.X > _window.Bounds.Width || point.Y > _window.Bounds.Height)
        {
            throw new InvalidOperationException($"hidden: '{name}' is off screen; scroll it into view first.");
        }

        return point;
    }

    private static IEnumerable<object> Options(System.Collections.IEnumerable? source, ItemCollection items) =>
        (source ?? items).Cast<object>();

    private static object FindOption(IEnumerable<object> options, string value, string name)
    {
        List<object> all = [.. options];
        var match = all.FirstOrDefault(item =>
            string.Equals(DataLabel(item), value, StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.ToString(), value, StringComparison.OrdinalIgnoreCase)
        );
        if (match is not null)
        {
            return match;
        }

        if (
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ordinal)
            && ordinal >= 1
            && ordinal <= all.Count
        )
        {
            return all[ordinal - 1];
        }

        var labels = string.Join(", ", all.Select(DataLabel));
        throw new InvalidOperationException($"not found: '{value}' is not an option of '{name}'. Options: {labels}.");
    }

    private static void ParseKey(string text, string modifiers, out Key key, out RawInputModifiers raw)
    {
        raw = ParseModifiers(modifiers);
        var name = text.Trim();
        var plus = name.LastIndexOf('+', StringComparison.Ordinal);
        if (plus > 0)
        {
            raw |= ParseModifiers(name[..plus]);
            name = name[(plus + 1)..].Trim();
        }

        if (!Enum.TryParse(name, ignoreCase: true, out key) || !Enum.IsDefined(key))
        {
            throw new InvalidOperationException($"not found: unknown key '{text}'.");
        }
    }

    private static RawInputModifiers ParseModifiers(string text)
    {
        var modifiers = RawInputModifiers.None;
        foreach (
            var part in text.Split(
                [' ', ',', '+'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            modifiers |= part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => RawInputModifiers.Control,
                "shift" => RawInputModifiers.Shift,
                "alt" or "option" => RawInputModifiers.Alt,
                "meta" or "cmd" or "command" or "win" => RawInputModifiers.Meta,
                _ => throw new InvalidOperationException($"not found: unknown modifier '{part}'."),
            };
        }

        return modifiers;
    }

    private static KeyModifiers ToKeyModifiers(RawInputModifiers raw)
    {
        var result = KeyModifiers.None;
        if (raw.HasFlag(RawInputModifiers.Control))
        {
            result |= KeyModifiers.Control;
        }

        if (raw.HasFlag(RawInputModifiers.Shift))
        {
            result |= KeyModifiers.Shift;
        }

        if (raw.HasFlag(RawInputModifiers.Alt))
        {
            result |= KeyModifiers.Alt;
        }

        if (raw.HasFlag(RawInputModifiers.Meta))
        {
            result |= KeyModifiers.Meta;
        }

        return result;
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
