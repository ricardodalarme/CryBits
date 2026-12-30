using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Panels.Shell;

/// <summary>Opening and saving the game folder and its recent list.</summary>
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
            AskNewProjectAsync,
            () => !_shell.IsBusy,
            _shell.Fault("New project")
        );
        OpenProjectCommand = new AsyncRelayCommand(
            AskOpenProjectAsync,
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

    /// <summary>When the draft last matched the folder, or <see langword="null"/>.</summary>
    public DateTime? SavedAt { get; private set; }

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
        // What is typed but not written yet belongs to the save.
        _shell.DefinitionModule.Flush();
        _shell.LocalizationModule.CommitTyped();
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

            _shell.Checking.RefreshFromSession();
            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    SavedAt = DateTime.Now;
                    _shell.Checking.ApplyDiagnostics(result.Diagnostics);
                    _shell.StatusMessage = "Saved.";
                    break;
                case SaveOutcome.NothingToSave:
                    _shell.StatusMessage = "Nothing to save.";
                    break;
                case SaveOutcome.ValidationBlocked:
                    _shell.Checking.ApplyDiagnostics(result.Diagnostics);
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
            _shell.Checking.SetWorkspaceTitle(folder.Folder.Path);
            _shell.StatusMessage = "Read the project again: its files changed outside the editor.";
            await _shell.Checking.ValidateAsync(ct).ConfigureAwait(true);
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

    /// <summary>Whether the window may close: there is nothing unsaved, or it was saved or given up.</summary>
    public Task<bool> ConfirmCloseAsync(CancellationToken ct = default) =>
        LeaveChangesAsync($"closing {Path.GetFileName(ProjectPath) ?? "the editor"}", ct);

    internal void RaiseStates()
    {
        NewProjectCommand.RaiseCanExecuteChanged();
        OpenProjectCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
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

    private async Task AskNewProjectAsync()
    {
        var request = await _dialogs
            .ShowAsync(new NewProjectDialog(_dialogs) { Title = "New project", PrimaryText = "Create" })
            .ConfigureAwait(true);
        if (request is null)
        {
            return;
        }

        Func<string, ProjectFolder> create = request.Starter
            ? static folder => ProjectFolder.Create(folder)
            : static folder => ProjectFolder.CreateEmpty(folder);
        await LoadProjectAsync(request.Folder, create, CancellationToken.None).ConfigureAwait(true);
    }

    private async Task AskOpenProjectAsync()
    {
        var path = await _dialogs
            .ShowAsync(new OpenProjectDialog(_dialogs, RecentProjects) { Title = "Open project", PrimaryText = "Open" })
            .ConfigureAwait(true);
        if (path is not null)
        {
            await OpenProjectAsync(path).ConfigureAwait(true);
        }
    }

    // True when nothing unsaved stands in the way: saved, given up, or there was nothing.
    private async Task<bool> LeaveChangesAsync(string before, CancellationToken ct)
    {
        if (_shell.Session is not { HasChanges: true } session)
        {
            return true;
        }

        var choice = await _dialogs
            .ShowAsync(UnsavedChangesDialog.For(session.DirtyDocuments.Count, before), ct)
            .ConfigureAwait(true);
        if (choice != UnsavedChoice.Save)
        {
            return choice == UnsavedChoice.Discard;
        }

        await SaveAsync(ct).ConfigureAwait(true);
        return _shell.Session is not { HasChanges: true };
    }

    private async Task LoadProjectAsync(string path, Func<string, ProjectFolder> load, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_shell.IsDisposed, _shell);
        if (!await LeaveChangesAsync("opening another project", ct).ConfigureAwait(true))
        {
            return;
        }

        _shell.Assistant.StopAssistant();
        _shell.IsBusy = true;
        _shell.StatusMessage = "Opening project…";
        try
        {
            var folder = new ProjectFolderStore(await Task.Run(() => load(path), ct).ConfigureAwait(true));
            Folder = folder;
            SavedAt = DateTime.Now;
            _images.Open(folder.Folder.Path);
            _shell.AttachSession(new ProjectSession(folder.Folder.Snapshot, folder, folder.Folder.Effects));
            _shell.Checking.SetWorkspaceTitle(folder.Folder.Path);
            RecentProjects = Workspace.RecentProjects.Add(
                _options.RecentProjectsFile,
                RecentProjects,
                folder.Folder.Path
            );
            _shell.StatusMessage = "Project opened.";
            await _shell.Checking.ValidateAsync(ct).ConfigureAwait(true);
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
