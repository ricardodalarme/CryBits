using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Services;

namespace CryBits.Editor.ViewModels;

public sealed partial class ShellViewModel
{
    private ProjectFolderStore? _folder;

    /// <summary>The command that picks an empty folder and writes a starter game into it.</summary>
    public AsyncRelayCommand NewProjectCommand { get; private set; } = null!;

    /// <summary>The command that picks and opens a project folder.</summary>
    public AsyncRelayCommand OpenProjectCommand { get; private set; } = null!;

    /// <summary>The command that saves the open project folder.</summary>
    public AsyncRelayCommand SaveCommand { get; private set; } = null!;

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
    public string? ProjectPath => _folder?.Folder.Path;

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
        var session = _session;
        var folder = _folder;
        if (session is null || folder is null)
        {
            StatusMessage = "Open a project before saving.";
            return;
        }

        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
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

            RefreshFromSession();
            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    ApplyDiagnostics(result.Diagnostics);
                    StatusMessage = "Saved.";
                    break;
                case SaveOutcome.NothingToSave:
                    StatusMessage = "Nothing to save.";
                    break;
                case SaveOutcome.ValidationBlocked:
                    ApplyDiagnostics(result.Diagnostics);
                    StatusMessage = "Not saved: fix the errors listed under Validation.";
                    break;
                case SaveOutcome.Conflict:
                    StatusMessage = $"Not saved. {result.Message}";
                    break;
                default:
                    StatusMessage = result.Message;
                    await _dialogs.ShowBlockingErrorAsync("Not saved", result.Message, ct).ConfigureAwait(true);
                    break;
            }
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    /// <summary>
    /// Reads the open project again when another program changed its files, such as an AI tool or a file
    /// manager. Unsaved changes are never thrown away for it: saving asks instead.
    /// </summary>
    public async Task ReloadIfChangedOutsideAsync(CancellationToken ct = default)
    {
        var store = _folder;
        if (store is null || _session is null || IsBusy)
        {
            return;
        }

        try
        {
            if (!store.Folder.ChangedOutside())
            {
                return;
            }

            if (_session.HasChanges)
            {
                StatusMessage = "Files changed outside the editor. Saving will ask before writing into them.";
                return;
            }

            IsBusy = true;
            var folder = new ProjectFolderStore(
                await Task.Run(() => EditorProjects.Open(store.Folder.Path, store.Folder.Effects), ct)
                    .ConfigureAwait(true)
            );
            // The author stays on the document they were looking at.
            var kind = _definitionModule.SelectedKind;
            var definition = _definitionModule.SelectedDefinition?.Id;
            var map = MapModule.Explorer.SelectedEntry?.Id;

            _folder = folder;
            _images.Open(folder.Folder.Path);
            Attach(new ProjectSession(folder.Folder.Snapshot, folder, folder.Folder.Effects));
            _definitionModule.SelectedKind = kind;
            _definitionModule.SelectedDefinition = _definitionModule.Definitions.FirstOrDefault(entry =>
                entry.Id == definition
            ) ?? _definitionModule.SelectedDefinition;
            MapModule.Explorer.SelectedEntry = MapModule.Explorer.FilteredMaps.FirstOrDefault(entry => entry.Id == map)
                ?? MapModule.Explorer.SelectedEntry;
            WorkspaceTitle = folder.Folder.Path;
            StatusMessage = "Read the project again: its files changed outside the editor.";
            await ValidateAsync(ct).ConfigureAwait(true);
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Files changed outside the editor and cannot be read: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    /// <summary>Whether the window may close: there is nothing unsaved, or the author gives it up.</summary>
    public async Task<bool> ConfirmCloseAsync(CancellationToken ct = default) =>
        _session?.HasChanges != true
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
            _animationsModule.Choose(made, notes);
        }
    }

    private async Task ImportAsync(Func<ProjectFolder, (Content.Assets.AssetCatalog Assets, string What)> import)
    {
        var session = _session;
        var store = _folder;
        if (session is null || store is null)
        {
            StatusMessage = "Open a project before importing.";
            return;
        }

        if (IsBusy)
        {
            StatusMessage = "Wait for the current operation to finish, then import again.";
            return;
        }

        IsBusy = true;
        try
        {
            var (assets, what) = await Task.Run(() => import(store.Folder)).ConfigureAwait(true);
            _images.Open(store.Folder.Path);
            session.ReplaceAssets(assets);
            AssetsModule.Show(store.Folder, session);
            StatusMessage = $"Imported {what}.";
            _ = ValidateAfterEditAsync();
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            StatusMessage = "Not imported.";
            await _dialogs.ShowBlockingErrorAsync("Cannot import", exception.Message).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Removes an image or sound nothing uses, after asking.</summary>
    public async Task RemoveAssetAsync(AssetId id)
    {
        var session = _session;
        var store = _folder;
        if (session is null || store is null || IsBusy || !session.TryGetDraftSnapshot(out var draft))
        {
            return;
        }

        // Removing is immediate, so what the saved files say counts as much as the draft.
        foreach (var content in new[] { draft, store.Folder.Snapshot })
        {
            var decision = AssetRemovalPolicy.Evaluate(id, AssetUsageIndex.Build(content));
            if (!decision.CanRemove)
            {
                StatusMessage = decision.Message;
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
            AssetsModule.Show(store.Folder, session);
            StatusMessage = $"Removed {name}.";
            _ = ValidateAfterEditAsync();
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowBlockingErrorAsync("Cannot remove", exception.Message).ConfigureAwait(true);
        }
    }

    private AssetId? EnsureBlankTile()
    {
        if (_session is not { } session || _folder is not { } store)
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
                AssetsModule.Show(store.Folder, session);
            }

            return BlankTileAsset.Id;
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            StatusMessage = exception.Message;
            return null;
        }
    }

    private void InitializeProjectCommands()
    {
        RecentProjects = Services.RecentProjects.Load(_options.RecentProjectsFile);
        NewProjectCommand = new AsyncRelayCommand(
            () => PickAsync("New project: choose an empty folder", NewProjectAsync),
            () => !IsBusy,
            Fault("New project")
        );
        OpenProjectCommand = new AsyncRelayCommand(
            () => PickAsync("Open project folder", OpenProjectAsync),
            () => !IsBusy,
            Fault("Open project")
        );
        SaveCommand = new AsyncRelayCommand(
            () => SaveAsync(),
            () => _folder is not null && _session?.HasChanges == true && !IsBusy,
            Fault("Save")
        );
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
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (
            _session?.HasChanges == true
            && !await _dialogs
                .ConfirmAsync("Unsaved changes", "Discard the unsaved changes and open another project?", ct)
                .ConfigureAwait(true)
        )
        {
            return;
        }

        StopAssistant();
        IsBusy = true;
        StatusMessage = "Opening project…";
        try
        {
            var folder = new ProjectFolderStore(await Task.Run(() => load(path), ct).ConfigureAwait(true));
            _folder = folder;
            _images.Open(folder.Folder.Path);
            Attach(new ProjectSession(folder.Folder.Snapshot, folder, folder.Folder.Effects));
            WorkspaceTitle = folder.Folder.Path;
            RecentProjects = Services.RecentProjects.Add(
                _options.RecentProjectsFile,
                RecentProjects,
                folder.Folder.Path
            );
            StatusMessage = "Project opened.";
            await ValidateAsync(ct).ConfigureAwait(true);
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            StatusMessage = "Could not open the project.";
            await _dialogs.ShowBlockingErrorAsync("Cannot open project", exception.Message, ct).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }
}
