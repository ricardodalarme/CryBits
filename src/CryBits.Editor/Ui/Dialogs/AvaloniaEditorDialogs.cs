using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using CryBits.Editor.Ui.Dialogs.Picking;

namespace CryBits.Editor.Ui.Dialogs;

/// <summary>
/// Dialogs shown inside the editor window, and the system folder picker. The last dialog is on top, so a
/// dialog can open another, such as a picker over a question.
/// </summary>
public sealed class AvaloniaEditorDialogs : ViewModelBase, IEditorDialogs
{
    private readonly ObservableCollection<EditorDialog> _open = [];

    /// <inheritdoc />
    public AvaloniaEditorDialogs Host => this;

    /// <inheritdoc />
    public TileSource? Tiles { get; set; }

    /// <summary>The dialog on top, or <see langword="null"/>.</summary>
    public EditorDialog? Current => _open.Count > 0 ? _open[^1] : null;

    /// <summary>Whether any dialog is open.</summary>
    public bool IsOpen => _open.Count > 0;

    /// <inheritdoc />
    public async Task<TResult> ShowAsync<TResult>(EditorDialog<TResult> dialog, CancellationToken ct = default)
    {
        _open.Add(dialog);
        Raise();
        try
        {
            return await dialog.Answer.WaitAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            _open.Remove(dialog);
            Raise();
        }
    }

    /// <inheritdoc />
    public async Task<string?> PickFolderAsync(string title, CancellationToken ct = default)
    {
        if (
            Application.Current?.ApplicationLifetime
            is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner }
        )
        {
            return null;
        }

        var folders = await owner
            .StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false })
            .ConfigureAwait(true);
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    private void Raise()
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(IsOpen));
    }
}
