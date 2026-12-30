namespace CryBits.Editor.Ui.Dialogs;

/// <summary>
/// The blocking interaction surface of the editor.
/// </summary>
/// <remarks>
/// A dialog is a view model that knows its own "yes" and "no" answers, so the window shows it and a fake
/// answers it without knowing which question it is.
/// </remarks>
public interface IEditorDialogs
{
    /// <summary>The dialogs the window draws over itself, or <see langword="null"/> when none are drawn.</summary>
    AvaloniaEditorDialogs? Host => null;

    /// <summary>Shows a dialog and completes with the author's answer.</summary>
    /// <param name="dialog">The dialog.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The answer.</returns>
    Task<TResult> ShowAsync<TResult>(EditorDialog<TResult> dialog, CancellationToken ct = default);

    /// <summary>Asks the author for a folder.</summary>
    /// <param name="title">The picker title.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The folder path, or <see langword="null"/> when the author cancelled.</returns>
    Task<string?> PickFolderAsync(string title, CancellationToken ct = default);
}
