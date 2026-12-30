using Nox.Avalonia;

namespace CryBits.Editor.Ui.Dialogs;

/// <summary>One line of a list dialog: what it is and what kind of thing.</summary>
public sealed record DialogRow(string Name, string Detail);

/// <summary>A destructive question that first shows what it touches.</summary>
public sealed class ChangeListDialog : EditorDialog<bool>
{
    /// <summary>The message above the list.</summary>
    public required string Message { get; init; }

    /// <summary>What would be affected.</summary>
    public IReadOnlyList<DialogRow> Rows { get; init; } = [];

    /// <summary>Whether there is a list to show.</summary>
    public bool HasRows => Rows.Count > 0;

    /// <inheritdoc />
    public override string Summary => $"{Title} {Message} {string.Join(", ", Rows.Select(static row => row.Name))}";

    /// <inheritdoc />
    public override bool Cancelled => false;

    /// <inheritdoc />
    public override bool Accepted => true;

    /// <summary>Delete something, listing the entries that use it.</summary>
    public static ChangeListDialog Delete(string name, string kind, IReadOnlyList<DialogRow> usedBy) =>
        new()
        {
            Title = $"Delete {name}?",
            Kind = DialogKind.Destructive,
            Message =
                usedBy.Count == 0
                    ? "Nothing uses it."
                    : FormattableString.Invariant(
                        $"It is used by {usedBy.Count} {(usedBy.Count == 1 ? "entry" : "entries")}. Their references will break:"
                    ),
            Rows = usedBy,
            PrimaryText = $"Delete {kind}",
        };

    /// <summary>Throw away the changes since the last save.</summary>
    public static ChangeListDialog Revert(IReadOnlyList<DialogRow> changed, DateTime? savedAt) =>
        new()
        {
            Title = "Revert to last save?",
            Kind = DialogKind.Destructive,
            Message = FormattableString.Invariant(
                $"{changed.Count} {(changed.Count == 1 ? "file" : "files")} changed{(savedAt is { } at ? $" since {at:HH:mm}" : string.Empty)}. Reverting discards these changes and cannot be undone."
            ),
            Rows = changed,
            PrimaryText = "Revert changes",
        };
}
