using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>What the fields of one form share.</summary>
/// <param name="Dialogs">The dialogs a reference is picked with, when there is a window to show them.</param>
/// <param name="Lists">How the lists of the form are drawn, by field name.</param>
internal sealed record FieldContext(Func<IEditorDialogs?> Dialogs, IReadOnlyDictionary<string, TableStyle> Lists)
{
    /// <summary>Joins several writes into one undo step.</summary>
    public Func<IDisposable?> UndoGroup { get; init; } = static () => null;
}

/// <summary>A list drawn as a table: these columns are the row, the others are edited below the selected row.</summary>
/// <param name="RowColumns">The names of the columns in the row.</param>
internal sealed record TableStyle(IReadOnlyList<string> RowColumns);
