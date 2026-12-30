using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Ui.Dialogs.Picking;
using Nox.Avalonia;

namespace CryBits.Editor.Panels.Agent;

/// <summary>
/// Non-blocking dialogs for the headless editor: errors are kept for the command reply, and every
/// question is answered "no" unless the command said <c>confirm</c>. A dialog that asks for input is
/// drawn in the window, so the agent fills it in by typing and clicking.
/// </summary>
public sealed class EditorAgentDialogs : IEditorDialogs
{
    /// <inheritdoc />
    public AvaloniaEditorDialogs Host { get; } = new();

    /// <inheritdoc />
    public TileSource? Tiles { get; set; }

    /// <summary>The newest blocking error, or <see langword="null"/>.</summary>
    public string? LastError { get; private set; }

    /// <summary>Whether the next question is answered "yes". One answer only.</summary>
    public bool ConfirmNext { get; set; }

    /// <summary>The newest question answered "no", or <see langword="null"/>.</summary>
    public string? Refused { get; private set; }

    /// <summary>The newest dialog that "yes" could not accept, because it still lacked input.</summary>
    public string? Incomplete { get; private set; }

    /// <summary>Clears what was remembered before an operation.</summary>
    public void Clear()
    {
        LastError = null;
        Refused = null;
        Incomplete = null;
        ConfirmNext = false;
    }

    /// <inheritdoc />
    public Task<TResult> ShowAsync<TResult>(EditorDialog<TResult> dialog, CancellationToken ct = default)
    {
        if (dialog.IsError)
        {
            LastError = dialog.Summary;
        }
        else if (dialog.IsForm && !ConfirmNext)
        {
            return Host.ShowAsync(dialog, ct);
        }
        else if (ConfirmNext && dialog.CanAccept)
        {
            ConfirmNext = false;
            // Leaving unsaved work behind is what "yes" means; saving is a command of its own.
            dialog.Choose(dialog is UnsavedChangesDialog ? DialogResult.Tertiary : DialogResult.Primary);
            return dialog.Answer;
        }
        else if (ConfirmNext)
        {
            ConfirmNext = false;
            Incomplete = dialog.Title;
        }
        else
        {
            Refused = dialog.Summary;
        }

        return Task.FromResult(dialog.Cancelled);
    }

    /// <inheritdoc />
    public Task<string?> PickFolderAsync(string title, CancellationToken ct = default) =>
        Task.FromResult<string?>(null);
}
