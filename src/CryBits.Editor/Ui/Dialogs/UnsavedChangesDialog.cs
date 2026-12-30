namespace CryBits.Editor.Ui.Dialogs;

/// <summary>What to do with unsaved changes before leaving them.</summary>
public enum UnsavedChoice
{
    /// <summary>Stay where the author is.</summary>
    Cancel,

    /// <summary>Save first, then leave.</summary>
    Save,

    /// <summary>Leave and lose the changes.</summary>
    Discard,
}

/// <summary>Save all, Discard or Cancel.</summary>
public sealed class UnsavedChangesDialog : EditorDialog<UnsavedChoice>
{
    /// <summary>The message.</summary>
    public required string Message { get; init; }

    /// <inheritdoc />
    public override string Summary => $"{Title}: {Message}";

    /// <inheritdoc />
    public override UnsavedChoice Cancelled => UnsavedChoice.Cancel;

    /// <inheritdoc />
    public override UnsavedChoice Accepted => UnsavedChoice.Save;

    /// <inheritdoc />
    protected override UnsavedChoice Alternative => UnsavedChoice.Discard;

    /// <summary>The question for a number of changed files.</summary>
    public static UnsavedChangesDialog For(int files, string before) =>
        new()
        {
            Title = "Unsaved changes",
            Message = FormattableString.Invariant(
                $"Save changes to {files} {(files == 1 ? "file" : "files")} before {before}?"
            ),
            PrimaryText = "Save all",
            TertiaryText = "Discard",
        };
}
