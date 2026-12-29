using System.Collections.ObjectModel;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Dialogs;
using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Panels.Assets;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Localization;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Rules;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Panels.Validation;
using CryBits.Editor.Play;
using CryBits.Editor.Rendering;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Panels.Shell;

/// <summary>
/// The shell view model: the open game, its panels, edits, validation and commands.
/// </summary>
/// <remarks>
/// The shell owns one <see cref="IProjectSession"/> at a time. Opening and saving, checking and
/// navigation, playing, and the assistant each live in their own class; the shell forwards their
/// public surface to the window.
/// </remarks>
public sealed class ShellViewModel : ViewModelBase, IDisposable
{
    private readonly EditorAssetImageSource _images = new();
    private readonly RulesEditorViewModel _rulesModule = new();
    private readonly ShellPlay _playing;
    private readonly ShellAssistant _assistant;
    private EditorModuleViewModel? _selectedModule;

    /// <summary>Creates the shell view model.</summary>
    /// <param name="dialogs">The blocking interaction port.</param>
    /// <param name="options">The shell options.</param>
    /// <param name="play">The Play service, or <see langword="null"/> to create the real one.</param>
    public ShellViewModel(IEditorDialogs dialogs, EditorShellOptions options, IEditorPlayService? play = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(options);

        Projects = new ShellProjects(this, dialogs, options, _images);
        MapModule = new MapEditorViewModel(_images)
        {
            Explorer = { BlankTile = Projects.EnsureBlankTile },
            Draft = { AssetName = _images.NameOf },
        };
        MapModule.Objects.EditEventRequested += OnEditEventRequested;
        DefinitionModule = new DefinitionEditorViewModel(
            _images.NameOf,
            assetThumbnail: id => _images.FileOf(id),
            images: _images,
            projectFolder: () => ProjectPath
        );
        TilesetModule = new TilesetEditorViewModel(_images);
        AnimationsModule = new AnimationsViewModel(_images) { ImportPictures = ImportPicturesAsync };
        LocalizationModule = new LocalizationEditorViewModel();
        AssetsModule = new AssetsViewModel(_images, ImportAssetAsync, RemoveAssetAsync);

        Modules =
        [
            MapModule,
            DefinitionModule,
            TilesetModule,
            AssetsModule,
            AnimationsModule,
            LocalizationModule,
            _rulesModule,
            new ValidationModuleViewModel(this),
        ];

        _selectedModule = Modules[0];
        Checking = new ShellValidation(this, options);
        _playing = new ShellPlay(this, options, play);
        _assistant = new ShellAssistant(this, dialogs);
        Projects.PropertyChanged += OnHelperChanged;
        Checking.PropertyChanged += OnHelperChanged;
        _playing.PropertyChanged += OnHelperChanged;
        _assistant.PropertyChanged += OnHelperChanged;

        UndoCommand = new RelayCommand(Undo, () => Session?.CanUndo == true);
        RedoCommand = new RelayCommand(Redo, () => Session?.CanRedo == true);
        RevertCommand = new RelayCommand(Revert, () => Session?.HasChanges == true);
    }

    /// <summary>The images and sounds of the open game.</summary>
    public AssetsViewModel AssetsModule { get; }

    /// <summary>The navigation modules in shell order.</summary>
    public IReadOnlyList<EditorModuleViewModel> Modules { get; }

    /// <summary>The map editor module, used by editor agents.</summary>
    internal MapEditorViewModel MapModule { get; }

    internal DefinitionEditorViewModel DefinitionModule { get; }

    internal TilesetEditorViewModel TilesetModule { get; }

    internal AnimationsViewModel AnimationsModule { get; }

    internal LocalizationEditorViewModel LocalizationModule { get; }

    internal ShellProjects Projects { get; }

    internal ShellValidation Checking { get; }

    internal IProjectSession? Session { get; private set; }

    internal bool IsDisposed { get; private set; }

    /// <summary>The validation diagnostics of the current draft.</summary>
    public ObservableCollection<DiagnosticItemViewModel> Diagnostics => Checking.Diagnostics;

    /// <summary>The document diff of the current draft.</summary>
    public ObservableCollection<DiffItemViewModel> DiffChanges => Checking.DiffChanges;

    /// <summary>The undo command.</summary>
    public RelayCommand UndoCommand { get; }

    /// <summary>The redo command.</summary>
    public RelayCommand RedoCommand { get; }

    /// <summary>The revert-all command.</summary>
    public RelayCommand RevertCommand { get; }

    /// <summary>The background validation command.</summary>
    public AsyncRelayCommand ValidateCommand => Checking.ValidateCommand;

    /// <summary>The command that opens the selected diagnostic's source document.</summary>
    public RelayCommand NavigateDiagnosticCommand => Checking.NavigateDiagnosticCommand;

    /// <summary>The workspace title line.</summary>
    public string WorkspaceTitle => Checking.WorkspaceTitle;

    /// <summary>The dirty-state summary.</summary>
    public string DirtySummary => Checking.DirtySummary;

    /// <summary>Whether the draft has changes.</summary>
    public bool IsDirty => Checking.IsDirty;

    /// <summary>The validation summary line.</summary>
    public string ValidationSummary => Checking.ValidationSummary;

    /// <summary>The number of blocking diagnostics.</summary>
    public int ErrorCount => Checking.ErrorCount;

    /// <summary>The number of warning diagnostics.</summary>
    public int WarningCount => Checking.WarningCount;

    /// <summary>Whether a validation pass is running.</summary>
    public bool IsValidating => Checking.IsValidating;

    /// <summary>Whether a workspace operation is running.</summary>
    public bool IsBusy
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value))
            {
                AssetsModule.CanImport = !value;
                RaiseCommandStates();
            }
        }
    }

    /// <summary>Whether the collapsible Validation and Play output panel is open.</summary>
    public bool IsBottomPanelOpen
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Whether a workspace is open.</summary>
    public bool IsWorkspaceOpen => Session is not null;

    /// <summary>The shell status line.</summary>
    public string StatusMessage
    {
        get;
        internal set => SetProperty(ref field, value);
    } = "Open a game folder to begin.";

    /// <summary>The last document the author navigated to.</summary>
    public string NavigationTarget => Checking.NavigationTarget;

    /// <summary>The diff summary line.</summary>
    public string DiffSummary => Checking.DiffSummary;

    /// <summary>The selected navigation module.</summary>
    public EditorModuleViewModel? SelectedModule
    {
        get => _selectedModule;
        set => SetProperty(ref _selectedModule, value);
    }

    /// <summary>The selected diagnostic.</summary>
    public DiagnosticItemViewModel? SelectedDiagnostic
    {
        get => Checking.SelectedDiagnostic;
        set => Checking.SelectedDiagnostic = value;
    }

    /// <summary>The command that picks an empty folder and writes a starter game into it.</summary>
    public AsyncRelayCommand NewProjectCommand => Projects.NewProjectCommand;

    /// <summary>The command that picks and opens a project folder.</summary>
    public AsyncRelayCommand OpenProjectCommand => Projects.OpenProjectCommand;

    /// <summary>The command that saves the open project folder.</summary>
    public AsyncRelayCommand SaveCommand => Projects.SaveCommand;

    /// <summary>The folders opened last, newest first.</summary>
    public IReadOnlyList<string> RecentProjects => Projects.RecentProjects;

    /// <summary>Choosing a recent folder opens it. The picker then shows nothing again.</summary>
    public string? SelectedRecentProject
    {
        get => Projects.SelectedRecentProject;
        set => Projects.SelectedRecentProject = value;
    }

    /// <summary>The open project folder, or <see langword="null"/>.</summary>
    public string? ProjectPath => Projects.ProjectPath;

    /// <summary>The command that saves, builds and starts the game.</summary>
    public AsyncRelayCommand PlayCommand => _playing.PlayCommand;

    /// <summary>The command that stops the game and server the Play button started.</summary>
    public RelayCommand StopPlayCommand => _playing.StopPlayCommand;

    /// <summary>Whether a Play session is running.</summary>
    public bool IsPlaying => _playing.IsPlaying;

    /// <summary>The Play status line.</summary>
    public string PlayStatus => _playing.PlayStatus;

    /// <summary>The captured server, client and problem output of Play.</summary>
    public string PlayOutput => _playing.PlayOutput;

    /// <summary>Enables or disables listening for an AI assistant on the open project.</summary>
    public RelayCommand ToggleAssistantCommand => _assistant.ToggleAssistantCommand;

    /// <summary>Stops the active AI assistant connection and ends its undo group.</summary>
    public RelayCommand StopAssistantCommand => _assistant.StopAssistantCommand;

    /// <summary>Whether the open editor is waiting for or serving an AI assistant.</summary>
    public bool IsAssistantListening => _assistant.IsAssistantListening;

    /// <summary>Whether an AI assistant is currently connected to this editor window.</summary>
    public bool IsAssistantConnected => _assistant.IsAssistantConnected;

    /// <summary>Whether the assistant activity bar should be shown.</summary>
    public bool IsAssistantBannerVisible => _assistant.IsAssistantBannerVisible;

    /// <summary>The label on the toolbar assistant button.</summary>
    public string AssistantButtonText => _assistant.AssistantButtonText;

    /// <summary>What the connected AI assistant is currently doing.</summary>
    public string AssistantActivity => _assistant.AssistantActivity;

    /// <summary>Edits one session, replacing the current one.</summary>
    /// <param name="session">The session; the shell disposes it.</param>
    /// <param name="title">What the title line says.</param>
    /// <param name="ct">The cancellation token.</param>
    public async Task ShowAsync(IProjectSession session, string title, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        Projects.ClearFolder();
        _images.Open(null);
        AttachSession(session);
        SetWorkspaceTitle(title);
        await ValidateAsync(ct).ConfigureAwait(true);
    }

    /// <summary>Attaches a session after a project open or reload.</summary>
    internal void AttachSession(IProjectSession session)
    {
        Session?.Dispose();
        Session = session;
        session.StateChanged += OnSessionStateChanged;
        AssetsModule.Show(Projects.Folder?.Folder, session);
        MapModule.AttachSession(session);
        DefinitionModule.AttachSession(session);
        TilesetModule.AttachSession(session);
        AnimationsModule.AttachSession(session);
        LocalizationModule.AttachSession(session);
        _rulesModule.AttachSession(session);
        Checking.RefreshFromSession();
        OnPropertyChanged(nameof(IsWorkspaceOpen));
        OnPropertyChanged(nameof(ProjectPath));
    }

    /// <summary>Stages one typed edit and starts a debounced background validation.</summary>
    /// <param name="edit">The edit to apply.</param>
    /// <param name="coalesceWithPrevious">
    /// When <see langword="true"/> and the edit continues a tile stroke, it joins the previous stroke's
    /// undo/redo group. Every applied edit is still part of the publish log.
    /// </param>
    public void ApplyEdit(WorkspaceEdit edit, bool coalesceWithPrevious = false)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (Session is null)
        {
            StatusMessage = "Open a workspace before editing.";
            return;
        }

        try
        {
            Session.Apply(edit, coalesceWithPrevious);
            StatusMessage = "Edit staged.";
        }
        catch (ArgumentException exception)
        {
            StatusMessage = exception.Message;
            return;
        }

        _ = Checking.ValidateAfterEditAsync();
    }

    /// <summary>Reverts the most recent edit.</summary>
    public void Undo()
    {
        if (Session is null || !Session.CanUndo)
        {
            return;
        }

        Session.Undo();
        StatusMessage = "Undo applied.";
        _ = Checking.ValidateAfterEditAsync();
    }

    /// <summary>Reapplies the most recently undone edit.</summary>
    public void Redo()
    {
        if (Session is null || !Session.CanRedo)
        {
            return;
        }

        Session.Redo();
        StatusMessage = "Redo applied.";
        _ = Checking.ValidateAfterEditAsync();
    }

    /// <summary>Removes every staged change.</summary>
    public void Revert()
    {
        if (Session is null || !Session.HasChanges)
        {
            return;
        }

        Session.RevertAll();
        StatusMessage = "All changes reverted.";
        _ = Checking.ValidateAfterEditAsync();
    }

    /// <summary>Runs validation on the current draft.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the newest result is published.</returns>
    public Task ValidateAsync(CancellationToken ct = default) => Checking.ValidateAsync(ct);

    /// <summary>Records the window hosting the shell so the Assistant button can start the bridge.</summary>
    /// <param name="window">The hosting window.</param>
    public void AttachWindow(ShellWindow window) => _assistant.AttachWindow(window);

    /// <summary>Starts listening for a local AI assistant on the open project.</summary>
    /// <param name="window">The shell window to drive, or <see langword="null"/> to use the attached window.</param>
    /// <param name="headless">Whether the window runs on the Avalonia headless platform (tests).</param>
    /// <returns>The running bridge.</returns>
    public EditorLiveAgentBridge EnableAssistant(ShellWindow? window = null, bool headless = false) =>
        _assistant.Enable(window, headless);

    /// <summary>Stops the connected AI assistant and disables incoming assistant connections.</summary>
    public void StopAssistant() => _assistant.StopAssistant();

    internal Task<bool> RequestAssistantConsentAsync(string clientName, CancellationToken ct) =>
        _assistant.RequestConsentAsync(clientName, ct);

    internal void OnAssistantConnected(string clientName) => _assistant.OnConnected(clientName);

    internal void OnAssistantDisconnected() => _assistant.OnDisconnected();

    internal void SetAssistantActivity(string activity) => _assistant.SetActivity(activity);

    internal void BeginAssistantUndoGroup(string? label = null) => _assistant.BeginUndoGroup(label);

    internal void EndAssistantUndoGroup() => _assistant.EndUndoGroup();

    /// <summary>Opens a project folder.</summary>
    public Task OpenProjectAsync(string path, CancellationToken ct = default) => Projects.OpenProjectAsync(path, ct);

    /// <summary>Writes a starter game into an empty folder and opens it.</summary>
    public Task NewProjectAsync(string path, CancellationToken ct = default) => Projects.NewProjectAsync(path, ct);

    /// <summary>Saves the open project folder, asking before writing into files another program changed.</summary>
    public Task SaveAsync(CancellationToken ct = default) => Projects.SaveAsync(ct);

    /// <summary>Reads the open project again when another program changed its files.</summary>
    public Task ReloadIfChangedOutsideAsync(CancellationToken ct = default) => Projects.ReloadIfChangedOutsideAsync(ct);

    /// <summary>Whether the window may close: there is nothing unsaved, or the author gives it up.</summary>
    public Task<bool> ConfirmCloseAsync(CancellationToken ct = default) => Projects.ConfirmCloseAsync(ct);

    /// <summary>Copies an image or sound into the open folder and lists it in the game.</summary>
    public Task ImportAssetAsync(string file, AssetUse use) => Projects.ImportAssetAsync(file, use);

    /// <summary>Puts single pictures together into one character sheet and adds it to the game.</summary>
    public Task ImportPicturesAsync(IReadOnlyList<string> files) => Projects.ImportPicturesAsync(files);

    /// <summary>Removes an image or sound nothing uses, after asking.</summary>
    public Task RemoveAssetAsync(AssetId id) => Projects.RemoveAssetAsync(id);

    /// <summary>Saves the open project, builds a game folder, starts its server and client.</summary>
    /// <param name="ct">Cancels the start.</param>
    /// <returns>A task that completes when the game is running or the start failed.</returns>
    public Task PlayAsync(CancellationToken ct = default) => _playing.PlayAsync(ct);

    /// <summary>Stops the game and server the Play button started.</summary>
    public void StopPlayback() => _playing.StopPlayback();

    /// <inheritdoc />
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        _assistant.Dispose();
        _playing.Dispose();
        Checking.Dispose();
        MapModule.Objects.EditEventRequested -= OnEditEventRequested;
        MapModule.DetachSession();
        MapModule.Dispose();
        DefinitionModule.Dispose();
        TilesetModule.Dispose();
        AnimationsModule.DetachSession();
        LocalizationModule.Dispose();
        if (Session is not null)
        {
            Session.StateChanged -= OnSessionStateChanged;
            Session.Dispose();
            Session = null;
        }
    }

    internal Action<Exception> Fault(string operation) =>
        exception => StatusMessage = FormattableString.Invariant($"{operation} failed: {exception.Message}");

    internal void SetWorkspaceTitle(string title) => Checking.SetWorkspaceTitle(title);

    internal void RefreshFromSession() => Checking.RefreshFromSession();

    internal void ApplyDiagnostics(IEnumerable<Diagnostic> diagnostics) => Checking.ApplyDiagnostics(diagnostics);

    private void OnHelperChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null)
        {
            OnPropertyChanged(e.PropertyName);
        }
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => RefreshFromSession();

    private void OnEditEventRequested(ContentId<EventDefinition> id)
    {
        var path = DocumentPath.Definition(id);
        SelectedModule = Modules.FirstOrDefault(module =>
            string.Equals(module.Id, ModuleFor(path), StringComparison.Ordinal)
        ) ?? SelectedModule;
        _ = DefinitionModule.Select(path);
    }

    internal void RaiseCommandStates()
    {
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
        RevertCommand.RaiseCanExecuteChanged();
        Checking.RaiseStates();
        Projects.RaiseStates();
        _playing.RaiseStates();
        _assistant.RaiseStates();
    }

    private static string ModuleFor(DocumentPath path) =>
        path.Kind switch
        {
            DocumentKind.Definition when path.Type == ContentType.Of<TilesetDefinition>() => "tilesets",
            DocumentKind.Definition => "definitions",
            DocumentKind.Map or DocumentKind.MapChunk => "maps",
            DocumentKind.Localization => "localization",
            DocumentKind.Asset => "animations",
            _ => "validation",
        };
}
