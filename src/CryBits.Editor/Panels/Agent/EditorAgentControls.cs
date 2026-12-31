using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Panels.Start;
using CryBits.Editor.Ui.Dialogs;
using Nox.Avalonia.Timeline;

namespace CryBits.Editor.Panels.Agent;

/// <summary>Names the controls of the shell window and finds them again by name.</summary>
internal sealed class EditorAgentControls(ShellWindow window)
{
    private readonly Dictionary<Control, string> _names = [];
    private readonly Dictionary<string, Control> _byName = [with(StringComparer.Ordinal)];

    public bool TryName(Control control, [NotNullWhen(true)] out string? name) => _names.TryGetValue(control, out name);

    public void Refresh()
    {
        var present = new HashSet<Control>();
        var ordered = new List<Control>();
        foreach (var control in window.GetVisualDescendants().OfType<Control>())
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

    public static bool IsCandidate(Control control)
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

    public static string KindOf(Control control) =>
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

    public static string Header(TabItem tab) => tab.Header?.ToString() ?? string.Empty;

    public static string FirstText(Control control) =>
        control
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(static block => block.IsVisible)
            .Select(static block => block.Text)
            .FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value))
        ?? string.Empty;

    public static string DataLabel(object? data) =>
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

    public Control Resolve(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("not found: a control name is required.");
        }

        Refresh();
        if (_byName.TryGetValue(name, out var found))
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

    public Point Center(Control control, string name)
    {
        // The middle is translated, not added to the corner: a control in a zoomed canvas is drawn smaller.
        var middle = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        if (control.TranslatePoint(middle, window) is not { } point)
        {
            throw new InvalidOperationException($"hidden: '{name}' is not in the window.");
        }

        if (point.X < 0 || point.Y < 0 || point.X > window.Bounds.Width || point.Y > window.Bounds.Height)
        {
            throw new InvalidOperationException($"hidden: '{name}' is off screen; scroll it into view first.");
        }

        return point;
    }
}
