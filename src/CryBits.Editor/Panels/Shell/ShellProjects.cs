using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Dialogs;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Rendering;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Panels.Shell;

/// <summary>Opening and saving the game folder, its assets and its recent list.</summary>
public sealed class ShellProjects : ViewModelBase
{
    private readonly ShellViewModel _shell;
    private readonly IEditorDialogs _dialogs;
    private readonly EditorShellOptions _options;
    private readonly EditorAssetImageSource _images;

    internal ShellProjects(
        ShellViewModel shell,
        IEditorDialogs dialogs,
        EditorShellOptions options,
        EditorAssetImageSource images
    )
    {
        _shell = shell;
        _dialogs = dialogs;
        _options = options;
        _images = images;
        RecentProjects = Workspace.RecentProjects.Load(_options.RecentProjectsFile);
        NewProjectCommand = new AsyncRelayCommand(
            () => PickAsync("New project: choose an empty folder", NewProjectAsync),
            () => !_shell.IsBusy,
            _shell.Fault("New project")
        );
        OpenProjectCommand = new AsyncRelayCommand(
            () => PickAsync("Open project folder", OpenProjectAsync),
            () => !_shell.IsBusy,
            _shell.Fault("Open project")
        );
        SaveCommand = new AsyncRelayCommand(
            () => SaveAsync(),
            () => Folder is not null && _shell.Session?.HasChanges == true && !_shell.IsBusy,
            _shell.Fault("Save")
        );
    }

    /// <summary>The command that picks an empty folder and writes a starter game into it.</summary>
    public AsyncRelayCommand NewProjectCommand { get; }

    /// <summary>The command that picks and opens a project folder.</summary>
    public AsyncRelayCommand OpenProjectCommand { get; }

    /// <summary>The command that saves the open project folder.</summary>
    public AsyncRelayCommand SaveCommand { get; }

    /// <summary>The folders opened last, newest first.</summary>
    public IReadOnlyList<string> RecentProjects
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>Choosing a recent folder opens it. The picker then shows nothing again.</summary>
    public string? SelectedRecentProject
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value is not null)
            {
                _ = OpenRecentProjectAsync(value);
            }
        }
    }

    /// <summary>The open project folder, or <see langword="null"/>.</summary>
    public string? ProjectPath => Folder?.Folder.Path;

    internal ProjectFolderStore? Folder { get; private set; }

    /// <summary>Clears the open folder without closing the session, as the shell shows another session.</summary>
    internal void ClearFolder()
    {
        Folder = null;
        OnPropertyChanged(nameof(ProjectPath));
    }

    /// <summary>Sets the open folder and raises the project path change.</summary>
    /// <param name="folder">The folder store, or <see langword="null"/>.</param>
    internal void SetFolder(ProjectFolderStore? folder)
    {
        Folder = folder;
        OnPropertyChanged(nameof(ProjectPath));
    }

    /// <summary>Opens a project folder.</summary>
    public Task OpenProjectAsync(string path, CancellationToken ct = default) =>
        LoadProjectAsync(path, static found => EditorProjects.Open(found), ct);

    /// <summary>Writes a starter game into an empty folder and opens it.</summary>
    public Task NewProjectAsync(string path, CancellationToken ct = default) =>
        LoadProjectAsync(path, static found => ProjectFolder.Create(found), ct);

    /// <summary>
    /// Saves the open project folder, asking before writing into files another program changed.
    /// </summary>
    public async Task SaveAsync(CancellationToken ct = default)
    {
        var session = _shell.Session;
        var folder = Folder;
        if (session is null || folder is null)
        {
            _shell.StatusMessage = "Open a project before saving.";
            return;
        }

        if (_shell.IsBusy)
        {
            return;
        }

        _shell.IsBusy = true;
        try
        {
            var result = await session.SaveAsync(ct).ConfigureAwait(true);
            if (
                result.Outcome == SaveOutcome.Conflict
                && folder.ChangedFiles.Count > 0
                && await _dialogs
                    .ConfirmAsync(
                        "Files changed outside the editor",
                        $"{string.Join(Environment.NewLine, folder.ChangedFiles)}{Environment.NewLine}{Environment.NewLine}Save your changes into them anyway? Their other values are kept, except in maps, which are replaced whole.",
                        ct
                    )
                    .ConfigureAwait(true)
            )
            {
                folder.OverwriteExternalChanges = true;
                result = await session.SaveAsync(ct).ConfigureAwait(true);
            }

            _shell.RefreshFromSession();
            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    _shell.ApplyDiagnostics(result.Diagnostics);
                    _shell.StatusMessage = "Saved.";
                    break;
                case SaveOutcome.NothingToSave:
                    _shell.StatusMessage = "Nothing to save.";
                    break;
                case SaveOutcome.ValidationBlocked:
                    _shell.ApplyDiagnostics(result.Diagnostics);
                    _shell.StatusMessage = "Not saved: fix the errors listed under Validation.";
                    break;
                case SaveOutcome.Conflict:
                    _shell.StatusMessage = $"Not saved. {result.Message}";
                    break;
                default:
                    _shell.StatusMessage = result.Message;
                    await _dialogs.ShowBlockingErrorAsync("Not saved", result.Message, ct).ConfigureAwait(true);
                    break;
            }
        }
        finally
        {
            _shell.IsBusy = false;
            _shell.RaiseCommandStates();
        }
    }

    /// <summary>
    /// Reads the open project again when another program changed its files, such as an AI tool or a file
    /// manager. Unsaved changes are never thrown away for it: saving asks instead.
    /// </summary>
    public async Task ReloadIfChangedOutsideAsync(CancellationToken ct = default)
    {
        var store = Folder;
        if (store is null || _shell.Session is null || _shell.IsBusy)
        {
            return;
        }

        try
        {
            if (!store.Folder.ChangedOutside())
            {
                return;
            }

            if (_shell.Session.HasChanges)
            {
                _shell.StatusMessage = "Files changed outside the editor. Saving will ask before writing into them.";
                return;
            }

            _shell.IsBusy = true;
            var folder = new ProjectFolderStore(
                await Task.Run(() => EditorProjects.Open(store.Folder.Path, store.Folder.Effects), ct)
                    .ConfigureAwait(true)
            );
            // The author stays on the document they were looking at.
            var kind = _shell.DefinitionModule.SelectedKind;
            var definition = _shell.DefinitionModule.SelectedDefinition?.Id;
            var map = _shell.MapModule.Explorer.SelectedEntry?.Id;

            Folder = folder;
            _images.Open(folder.Folder.Path);
            _shell.AttachSession(new ProjectSession(folder.Folder.Snapshot, folder, folder.Folder.Effects));
            _shell.DefinitionModule.SelectedKind = kind;
            _shell.DefinitionModule.SelectedDefinition = _shell.DefinitionModule.Definitions.FirstOrDefault(entry =>
                entry.Id == definition
            ) ?? _shell.DefinitionModule.SelectedDefinition;
            _shell.MapModule.Explorer.SelectedEntry = _shell.MapModule.Explorer.FilteredMaps.FirstOrDefault(entry =>
                entry.Id == map
            ) ?? _shell.MapModule.Explorer.SelectedEntry;
            _shell.SetWorkspaceTitle(folder.Folder.Path);
            _shell.StatusMessage = "Read the project again: its files changed outside the editor.";
            await _shell.ValidateAsync(ct).ConfigureAwait(true);
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            _shell.StatusMessage = $"Files changed outside the editor and cannot be read: {exception.Message}";
        }
        finally
        {
            _shell.IsBusy = false;
            _shell.RaiseCommandStates();
        }
    }

    /// <summary>Whether the window may close: there is nothing unsaved, or the author gives it up.</summary>
    public async Task<bool> ConfirmCloseAsync(CancellationToken ct = default) =>
        _shell.Session?.HasChanges != true
        || await _dialogs
            .ConfirmAsync("Unsaved changes", "Close the editor and lose the unsaved changes?", ct)
            .ConfigureAwait(true);

    /// <summary>Copies an image or sound into the open folder and lists it in the game.</summary>
    public Task ImportAssetAsync(string file, AssetUse use) =>
        ImportAsync(folder => (folder.Import(file, use), Path.GetFileName(file)));

    /// <summary>Puts single pictures together into one character sheet and adds it to the game.</summary>
    public async Task ImportPicturesAsync(IReadOnlyList<string> files)
    {
        var made = default(AssetId);
        IReadOnlyList<string> notes = [];
        await ImportAsync(folder =>
            {
                var result = folder.ImportPictures(files);
                (made, notes) = (result.Sheet, result.Notes);
                return (result.Assets, FormattableString.Invariant($"{files.Count} pictures as one sheet"));
            })
            .ConfigureAwait(true);
        if (!made.IsEmpty)
        {
            _shell.AnimationsModule.Choose(made, notes);
        }
    }

    /// <summary>Removes an image or sound nothing uses, after asking.</summary>
    public async Task RemoveAssetAsync(AssetId id)
    {
        var session = _shell.Session;
        var store = Folder;
        if (session is null || store is null || _shell.IsBusy || !session.TryGetDraftSnapshot(out var draft))
        {
            return;
        }

        // Removing is immediate, so what the saved files say counts as much as the draft.
        foreach (var content in new[] { draft, store.Folder.Snapshot })
        {
            var decision = AssetRemovalPolicy.Evaluate(id, AssetUsageIndex.Build(content));
            if (!decision.CanRemove)
            {
                _shell.StatusMessage = decision.Message;
                return;
            }
        }

        var name = Path.GetFileName(_images.FileOf(id)) ?? "this file";
        if (
            !await _dialogs
                .ConfirmAsync("Remove file", $"Delete {name} from the game folder? This cannot be undone.")
                .ConfigureAwait(true)
        )
        {
            return;
        }

        try
        {
            var assets = store.Folder.Remove(id);
            _images.Open(store.Folder.Path);
            session.ReplaceAssets(assets);
            _shell.AssetsModule.Show(store.Folder, session);
            _shell.StatusMessage = $"Removed {name}.";
            _ = _shell.Checking.ValidateAfterEditAsync();
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowBlockingErrorAsync("Cannot remove", exception.Message).ConfigureAwait(true);
        }
    }

    internal AssetId? EnsureBlankTile()
    {
        if (_shell.Session is not { } session || Folder is not { } store)
        {
            return null;
        }

        try
        {
            if (!store.Folder.Snapshot.Assets.TryGet(BlankTileAsset.Id, out _))
            {
                var assets = store.Folder.EnsureBlankTile();
                _images.Open(store.Folder.Path);
                session.ReplaceAssets(assets);
                _shell.AssetsModule.Show(store.Folder, session);
            }

            return BlankTileAsset.Id;
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            _shell.StatusMessage = exception.Message;
            return null;
        }
    }

    internal void RaiseStates()
    {
        NewProjectCommand.RaiseCanExecuteChanged();
        OpenProjectCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
    }

    private async Task ImportAsync(Func<ProjectFolder, (Content.Assets.AssetCatalog Assets, string What)> import)
    {
        var session = _shell.Session;
        var store = Folder;
        if (session is null || store is null)
        {
            _shell.StatusMessage = "Open a project before importing.";
            return;
        }

        if (_shell.IsBusy)
        {
            _shell.StatusMessage = "Wait for the current operation to finish, then import again.";
            return;
        }

        _shell.IsBusy = true;
        try
        {
            var (assets, what) = await Task.Run(() => import(store.Folder)).ConfigureAwait(true);
            _images.Open(store.Folder.Path);
            session.ReplaceAssets(assets);
            _shell.AssetsModule.Show(store.Folder, session);
            _shell.StatusMessage = $"Imported {what}.";
            _ = _shell.Checking.ValidateAfterEditAsync();
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            _shell.StatusMessage = "Not imported.";
            await _dialogs.ShowBlockingErrorAsync("Cannot import", exception.Message).ConfigureAwait(true);
        }
        finally
        {
            _shell.IsBusy = false;
            _shell.RaiseCommandStates();
        }
    }

    private async Task OpenRecentProjectAsync(string path)
    {
        // Opening reorders the list. A picker that still has a selection would keep its position, so it
        // would pick the folder that moved there and open that one, without end. Clear it first, after
        // the picker has finished selecting.
        await Task.Yield();
        SelectedRecentProject = null;
        await OpenProjectAsync(path).ConfigureAwait(true);
    }

    private async Task PickAsync(string title, Func<string, CancellationToken, Task> open)
    {
        if (await _dialogs.PickFolderAsync(title).ConfigureAwait(true) is { } path)
        {
            await open(path, CancellationToken.None).ConfigureAwait(true);
        }
    }

    private async Task LoadProjectAsync(string path, Func<string, ProjectFolder> load, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_shell.IsDisposed, _shell);
        if (
            _shell.Session?.HasChanges == true
            && !await _dialogs
                .ConfirmAsync("Unsaved changes", "Discard the unsaved changes and open another project?", ct)
                .ConfigureAwait(true)
        )
        {
            return;
        }

        _shell.StopAssistant();
        _shell.IsBusy = true;
        _shell.StatusMessage = "Opening project…";
        try
        {
            var folder = new ProjectFolderStore(await Task.Run(() => load(path), ct).ConfigureAwait(true));
            Folder = folder;
            _images.Open(folder.Folder.Path);
            _shell.AttachSession(new ProjectSession(folder.Folder.Snapshot, folder, folder.Folder.Effects));
            _shell.SetWorkspaceTitle(folder.Folder.Path);
            RecentProjects = Workspace.RecentProjects.Add(
                _options.RecentProjectsFile,
                RecentProjects,
                folder.Folder.Path
            );
            _shell.StatusMessage = "Project opened.";
            await _shell.ValidateAsync(ct).ConfigureAwait(true);
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            _shell.StatusMessage = "Could not open the project.";
            await _dialogs.ShowBlockingErrorAsync("Cannot open project", exception.Message, ct).ConfigureAwait(true);
        }
        finally
        {
            _shell.IsBusy = false;
            _shell.RaiseCommandStates();
        }
    }
}
