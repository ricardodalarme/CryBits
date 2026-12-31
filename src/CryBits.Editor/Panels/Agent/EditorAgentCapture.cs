using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Controls;
using Nox.Avalonia.Timeline;

namespace CryBits.Editor.Panels.Agent;

/// <summary>Reads the named controls and the editor state into a snapshot.</summary>
internal sealed class EditorAgentCapture(ShellWindow window, EditorViewModel editor, EditorAgentControls controls)
{
    /// <summary>Captures the current snapshot without waiting.</summary>
    /// <returns>The snapshot.</returns>
    public EditorSnapshot Capture()
    {
        controls.Refresh();
        var listed = new List<EditorControl>();
        foreach (var control in window.GetVisualDescendants().OfType<Control>())
        {
            if (!controls.TryName(control, out var name) || !EditorAgentControls.IsCandidate(control))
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

            var origin = control.TranslatePoint(default, window) ?? default;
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

            listed.Add(
                new EditorControl(
                    name,
                    EditorAgentControls.KindOf(control),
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

        var state = editor.Workspace is { } shell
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
                editor.Start.Error ?? "No project is open.",
                false,
                string.Empty,
                string.Empty,
                0,
                0,
                editor.IsBusy,
                false,
                []
            );
        return new EditorSnapshot(state, listed);
    }

    private static string? ShownText(Control control) =>
        control switch
        {
            TextBlock block => block.Text,
            TabItem tab => EditorAgentControls.Header(tab),
            ListBoxItem item => string.IsNullOrWhiteSpace(EditorAgentControls.FirstText(item))
                ? EditorAgentControls.DataLabel(item.DataContext)
                : EditorAgentControls.FirstText(item),
            ContentControl { Content: Control } content when content is Button or CheckBox =>
                EditorAgentControls.FirstText(content) is { Length: > 0 } shown ? shown : null,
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
            ComboBox combo => EditorAgentControls.DataLabel(combo.SelectedItem) is { Length: > 0 } chosen
                ? chosen
                : combo.Text,
            ListBox list => EditorAgentControls.DataLabel(list.SelectedItem),
            _ => null,
        };
}
