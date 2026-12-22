namespace CryBits.Editors.Services;

/// <summary>
/// The blocking interaction surface the shell uses for conflicts and confirmations.
/// </summary>
/// <remarks>
/// Dialogs live behind a port so view-model tests never create a window and the shell can present a
/// stale-base conflict without owning platform code.
/// </remarks>
public interface IEditorDialogs
{
    /// <summary>Shows a blocking error and completes when the author dismisses it.</summary>
    /// <param name="title">The dialog title.</param>
    /// <param name="message">The message.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the dialog closes.</returns>
    Task ShowBlockingErrorAsync(string title, string message, CancellationToken ct = default);

    /// <summary>Asks the author to confirm an operation.</summary>
    /// <param name="title">The dialog title.</param>
    /// <param name="message">The message.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the author confirmed.</returns>
    Task<bool> ConfirmAsync(string title, string message, CancellationToken ct = default);

    /// <summary>Asks the author for a folder.</summary>
    /// <param name="title">The picker title.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The folder path, or <see langword="null"/> when the author cancelled.</returns>
    Task<string?> PickFolderAsync(string title, CancellationToken ct = default);
}
