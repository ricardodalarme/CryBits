using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Audio;
using CryBits.Editor.Panels.Definitions.Kinds;
using CryBits.Editor.Panels.Start;
using CryBits.Editor.Play;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using CryBits.Processes;

namespace CryBits.Editor.Panels.Shell;

/// <summary>
/// What the editor window shows: the start screen, or the workspace of the one open project.
/// </summary>
/// <remarks>Opening or creating a project builds a new workspace; closing it returns to the start screen.</remarks>
public sealed class EditorViewModel : ViewModelBase, IDisposable, IStatusLine
{
    private bool _disposed;

    /// <summary>Creates the editor with the start screen showing.</summary>
    /// <param name="dialogs">The blocking interaction port.</param>
    /// <param name="options">The shell options.</param>
    /// <param name="play">The Play service, or <see langword="null"/> to create the real one.</param>
    /// <param name="kinds">The definition kinds, or <see langword="null"/> for the built-in ones.</param>
    /// <param name="audio">The speakers Assets plays sounds on, or <see langword="null"/> for the computer's.</param>
    public EditorViewModel(
        IEditorDialogs dialogs,
        EditorShellOptions options,
        IEditorPlayService? play = null,
        DefinitionKindCatalog? kinds = null,
        IAudioOutput? audio = null
    )
    {
        Options = options;
        Dialogs = dialogs;
        Kinds = kinds;
        Audio = audio ?? new OpenAlOutput();
        Play = play
            ?? new EditorPlayService(
                options.Play ?? new EditorPlayOptions(),
                new SystemProcessRunner(),
                new EditorPlayGameBuilder()
            );
        Theme = new ShellTheme(options);
        Start = new StartViewModel(this, dialogs, options);
    }

    // A field that refuses its text says why on the status line of the window it is in.
    string IStatusLine.StatusMessage
    {
        set => Workspace?.StatusMessage = value;
    }

    /// <summary>The start screen.</summary>
    public StartViewModel Start { get; }

    /// <summary>The workspace of the open project, or <see langword="null"/> on the start screen.</summary>
    public ShellViewModel? Workspace
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(Content));
            }
        }
    }

    /// <summary>The screen the window shows.</summary>
    public object Content => (object?)Workspace ?? Start;

    /// <summary>The dialogs the window shows, or <see langword="null"/> when another port answers them.</summary>
    public AvaloniaEditorDialogs? DialogHost => Dialogs.Host;

    /// <summary>Dark or light.</summary>
    public ShellTheme Theme { get; }

    /// <summary>Whether a project is being read.</summary>
    public bool IsBusy
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                Workspace?.IsBusy = value;
                Start.RaiseStates();
            }
        }
    }

    internal IEditorDialogs Dialogs { get; }

    internal EditorShellOptions Options { get; }

    internal IEditorPlayService Play { get; }

    internal DefinitionKindCatalog? Kinds { get; }

    internal IAudioOutput Audio { get; }

    /// <summary>The window showing the editor, which the AI assistant drives.</summary>
    internal ShellWindow? Window { get; set; }

    /// <summary>
    /// Opens what the editor was started with: the asked folder, or the last project when the author wants
    /// that.
    /// </summary>
    /// <param name="requested">The project folder on the command line, or <see langword="null"/>.</param>
    public async Task StartAsync(string? requested)
    {
        if ((requested ?? Start.ProjectToReopen) is { } path)
        {
            await OpenProjectAsync(path).ConfigureAwait(true);
        }
    }

    /// <summary>Opens a project folder.</summary>
    /// <returns>Whether it is now open. When it is not, the start screen or a dialog says why.</returns>
    public Task<bool> OpenProjectAsync(string path, CancellationToken ct = default) =>
        LoadAsync(path, static found => EditorProjects.Open(found), ct);

    /// <summary>Writes a starter game into an empty folder and opens it.</summary>
    /// <returns>Whether it is now open.</returns>
    public Task<bool> NewProjectAsync(string path, CancellationToken ct = default) =>
        LoadAsync(path, static found => ProjectFolder.Create(found), ct);

    /// <summary>Edits a session that has no game folder behind it.</summary>
    /// <param name="session">The session; the workspace disposes it.</param>
    /// <param name="title">What the title line says.</param>
    /// <param name="ct">The cancellation token.</param>
    public async Task<ShellViewModel> ShowAsync(IProjectSession session, string title, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var workspace = Replace(new ShellViewModel(this, session, folder: null, title));
        await workspace.Checking.ValidateAsync(ct).ConfigureAwait(true);
        return workspace;
    }

    /// <summary>Leaves the open project for the start screen, after asking about unsaved changes.</summary>
    public async Task CloseProjectAsync(CancellationToken ct = default)
    {
        if (Workspace is not { } workspace)
        {
            return;
        }

        if (await workspace.Projects.LeaveChangesAsync("closing the project", ct).ConfigureAwait(true))
        {
            Start.Refresh();
            Replace(null);
        }
    }

    /// <summary>Asks for a name, place and template, and creates the project.</summary>
    public async Task AskNewProjectAsync()
    {
        var request = await Dialogs
            .ShowAsync(new NewProjectDialog(Dialogs) { Title = "New project", PrimaryText = "Create" })
            .ConfigureAwait(true);
        if (request is null)
        {
            return;
        }

        Func<string, ProjectFolder> create = request.Starter
            ? static folder => ProjectFolder.Create(folder)
            : static folder => ProjectFolder.CreateEmpty(folder);
        await LoadAsync(request.Folder, create, CancellationToken.None).ConfigureAwait(true);
    }

    /// <summary>Whether the window may close: there is nothing unsaved, or it was saved or given up.</summary>
    public Task<bool> ConfirmCloseAsync(CancellationToken ct = default) =>
        Workspace?.Projects.ConfirmCloseAsync(ct) ?? Task.FromResult(true);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Replace(null);
        Play.Dispose();
    }

    private async Task<bool> LoadAsync(string path, Func<string, ProjectFolder> load, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (
            IsBusy
            || Workspace is { } open
                && !await open.Projects.LeaveChangesAsync("opening another project", ct).ConfigureAwait(true)
        )
        {
            return false;
        }

        Workspace?.Assistant.StopAssistant();
        Start.Error = null;
        IsBusy = true;
        ShellViewModel workspace;
        try
        {
            Workspace?.StatusMessage = "Opening project…";
            var folder = new ProjectFolderStore(await Task.Run(() => load(path), ct).ConfigureAwait(true));
            workspace = Replace(
                new ShellViewModel(
                    this,
                    new ProjectSession(folder.Folder.Snapshot, folder, folder.Folder.Effects),
                    folder,
                    folder.Folder.Path
                )
            );
            Start.Remember(folder.Folder.Path);
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            Start.Error = $"Cannot open {path}: {exception.Message}";
            if (Workspace is { } kept)
            {
                kept.StatusMessage = "Could not open the project.";
                await Dialogs.ShowBlockingErrorAsync("Cannot open project", exception.Message, ct).ConfigureAwait(true);
            }

            return false;
        }
        finally
        {
            IsBusy = false;
        }

        workspace.StatusMessage = "Project opened.";
        await workspace.Checking.ValidateAsync(ct).ConfigureAwait(true);
        return true;
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(next))]
    private ShellViewModel? Replace(ShellViewModel? next)
    {
        var old = Workspace;
        Workspace = next;
        old?.Dispose();
        return next;
    }
}
