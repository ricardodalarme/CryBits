using CryBits.Editors.Folders;
using CryBits.Editors.Services;

namespace CryBits.Editors.ViewModels;

public sealed partial class ShellViewModel
{
    private ProjectFolderGateway? _folder;
    private IReadOnlyList<string> _recentProjects = [];

    /// <summary>The command that picks an empty folder and writes a starter game into it.</summary>
    public AsyncRelayCommand NewProjectCommand { get; private set; } = null!;

    /// <summary>The command that picks and opens a project folder.</summary>
    public AsyncRelayCommand OpenProjectCommand { get; private set; } = null!;

    /// <summary>The command that saves the open project folder.</summary>
    public AsyncRelayCommand SaveCommand { get; private set; } = null!;

    /// <summary>The folders opened last, newest first.</summary>
    public IReadOnlyList<string> RecentProjects
    {
        get => _recentProjects;
        private set => SetProperty(ref _recentProjects, value);
    }

    /// <summary>Choosing a recent folder opens it.</summary>
    public string? SelectedRecentProject
    {
        get => null;
        set
        {
            if (value is not null)
            {
                _ = OpenProjectAsync(value);
            }
        }
    }

    /// <summary>The open project folder, or <see langword="null"/>.</summary>
    public string? ProjectPath => _folder?.Path;

    /// <summary>Opens a project folder.</summary>
    public Task OpenProjectAsync(string path, CancellationToken ct = default) =>
        LoadProjectAsync(path, ProjectFolder.Open, ct);

    /// <summary>Writes a starter game into an empty folder and opens it.</summary>
    public Task NewProjectAsync(string path, CancellationToken ct = default) =>
        LoadProjectAsync(path, ProjectFolder.Create, ct);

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

        IsBusy = true;
        try
        {
            var result = await session.PublishAsync(ct).ConfigureAwait(true);
            if (result.Outcome == EditorPublishOutcome.Conflict &&
                folder.ChangedFiles.Count > 0 &&
                await _dialogs
                    .ConfirmAsync(
                        "Files changed outside the editor",
                        $"{string.Join(Environment.NewLine, folder.ChangedFiles)}{Environment.NewLine}{Environment.NewLine}Save your changes into them anyway? Their other values are kept.",
                        ct)
                    .ConfigureAwait(true))
            {
                folder.OverwriteExternalChanges = true;
                result = await session.PublishAsync(ct).ConfigureAwait(true);
            }

            RefreshFromSession();
            switch (result.Outcome)
            {
                case EditorPublishOutcome.Published:
                    ApplyDiagnostics(result.Diagnostics);
                    StatusMessage = "Saved.";
                    break;
                case EditorPublishOutcome.NothingToPublish:
                    StatusMessage = "Nothing to save.";
                    break;
                case EditorPublishOutcome.ValidationBlocked:
                    ApplyDiagnostics(result.Diagnostics);
                    StatusMessage = "Not saved: fix the errors listed under Validation.";
                    break;
                case EditorPublishOutcome.Conflict:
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

    private void InitializeProjectCommands()
    {
        RecentProjects = Services.RecentProjects.Load(_options.RecentProjectsFile);
        NewProjectCommand = new AsyncRelayCommand(
            () => PickAsync("New project: choose an empty folder", NewProjectAsync),
            () => !IsBusy,
            Fault("New project"));
        OpenProjectCommand = new AsyncRelayCommand(
            () => PickAsync("Open project folder", OpenProjectAsync),
            () => !IsBusy,
            Fault("Open project"));
        SaveCommand = new AsyncRelayCommand(
            () => SaveAsync(),
            () => _folder is not null && _session?.HasChanges == true && !IsBusy,
            Fault("Save"));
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
        if (_session?.HasChanges == true &&
            !await _dialogs
                .ConfirmAsync("Unsaved changes", "Discard the unsaved changes and open another project?", ct)
                .ConfigureAwait(true))
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Opening project…";
        try
        {
            var folder = new ProjectFolderGateway(await Task.Run(() => load(path), ct).ConfigureAwait(true));
            var snapshot = await folder.OpenBaseAsync(default, ct).ConfigureAwait(true);
            _folder = folder;
            _images.Open(folder.Path);
            Attach(new EditorWorkspaceSession(snapshot, folder, _options.AuditIdentity, _assetPayloads));
            WorkspaceTitle = folder.Path;
            RecentProjects = Services.RecentProjects.Add(_options.RecentProjectsFile, RecentProjects, folder.Path);
            StatusMessage = "Project opened.";
            await ValidateAsync(ct).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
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
