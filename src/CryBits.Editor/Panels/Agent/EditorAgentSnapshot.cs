namespace CryBits.Editor.Panels.Agent;

/// <summary>One control an agent can see or act on in the editor snapshot.</summary>
/// <param name="Name">The stable name; the same control keeps its name between calls.</param>
/// <param name="Kind">The control kind, such as <c>Button</c> or <c>TextBox</c>.</param>
/// <param name="Text">The shown text or content, when any.</param>
/// <param name="Value">The current value of an input, when any.</param>
/// <param name="Enabled">Whether the control accepts input.</param>
/// <param name="X">The left edge in window pixels.</param>
/// <param name="Y">The top edge in window pixels.</param>
/// <param name="Width">The width in window pixels.</param>
/// <param name="Height">The height in window pixels.</param>
/// <param name="Checked">Whether a toggle or check box is checked, when applicable.</param>
public sealed record EditorControl(
    string Name,
    string Kind,
    string? Text = null,
    string? Value = null,
    bool Enabled = true,
    int X = 0,
    int Y = 0,
    int Width = 0,
    int Height = 0,
    bool? Checked = null
);

/// <summary>The editor state shown above the controls.</summary>
/// <param name="Project">The open project folder, or <see langword="null"/>.</param>
/// <param name="Module">The selected module id.</param>
/// <param name="Title">The workspace title.</param>
/// <param name="Status">The status message.</param>
/// <param name="Dirty">Whether the draft has unsaved changes.</param>
/// <param name="DirtySummary">The dirty summary line.</param>
/// <param name="Validation">The validation summary line.</param>
/// <param name="Errors">The number of blocking diagnostics.</param>
/// <param name="Warnings">The number of warnings.</param>
/// <param name="Busy">Whether an operation is running.</param>
/// <param name="Validating">Whether validation is running.</param>
/// <param name="Diagnostics">The current diagnostics as text lines.</param>
public sealed record EditorState(
    string? Project,
    string? Module,
    string Title,
    string Status,
    bool Dirty,
    string DirtySummary,
    string Validation,
    int Errors,
    int Warnings,
    bool Busy,
    bool Validating,
    IReadOnlyList<string> Diagnostics
);

/// <summary>What one snapshot of the editor contains.</summary>
/// <param name="State">The editor state.</param>
/// <param name="Controls">The visible meaningful controls in visual order.</param>
public sealed record EditorSnapshot(EditorState State, IReadOnlyList<EditorControl> Controls);
