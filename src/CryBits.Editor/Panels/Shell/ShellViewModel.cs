using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Audio;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Panels.Assets;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Definitions.Kinds;
using CryBits.Editor.Panels.Localization;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Rules;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Panels.Validation;
using CryBits.Editor.Play;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Ui.Dialogs.Picking;
using CryBits.Editor.Ui.Navigation;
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
public sealed partial class ShellViewModel : ViewModelBase, IDisposable, IStatusLine
{
    string IStatusLine.StatusMessage
    {
        set => StatusMessage = value;
    }

    private readonly EditorAssetImageSource _images = new();
    private readonly RulesEditorViewModel _rulesModule = new();
    private EditorModuleViewModel? _selectedModule;

    /// <summary>Creates the shell view model.</summary>
    /// <param name="dialogs">The blocking interaction port.</param>
    /// <param name="options">The shell options.</param>
    /// <param name="play">The Play service, or <see langword="null"/> to create the real one.</param>
    /// <param name="kinds">The definition kinds, or <see langword="null"/> for the built-in ones.</param>
    /// <param name="audio">The speakers Assets plays sounds on, or <see langword="null"/> for the computer's.</param>
    public ShellViewModel(
        IEditorDialogs dialogs,
        EditorShellOptions options,
        IEditorPlayService? play = null,
        DefinitionKindCatalog? kinds = null,
        IAudioOutput? audio = null
    )
    {
        Dialogs = dialogs;
        dialogs.Tiles = new TileSource(
            () => Session is { } session && session.TryGetDraftSnapshot(out var draft) ? draft : null,
            _images
        );
        Projects = new ShellProjects(this, dialogs, options, _images);
        Assets = new ShellAssets(this, dialogs, _images);
        MapModule = new MapEditorViewModel(_images)
        {
            Explorer = { BlankTile = Assets.EnsureBlankTile },
            Draft = { AssetName = _images.NameOf },
        };
        MapModule.Objects.EditEventRequested += OnEditEventRequested;
        DefinitionModule = new DefinitionEditorViewModel(
            _images.NameOf,
            assetThumbnail: id => _images.FileOf(id),
            images: _images,
            projectFolder: () => Projects.ProjectPath,
            kinds: kinds
        );
        TilesetModule = new TilesetEditorViewModel(_images);
        AnimationsModule = new AnimationsViewModel(_images)
        {
            ImportPictures = Assets.ImportPicturesAsync,
            AddSheet = () => AssetsModule!.ImportAsync([], "Characters"),
        };
        LocalizationModule = new LocalizationEditorViewModel();
        AssetsModule = new AssetsViewModel(
            _images,
            Assets.ImportAssetAsync,
            Assets.RemoveAssetAsync,
            audio ?? new OpenAlOutput()
        );

        Modules =
        [
            MapModule,
            DefinitionModule,
            TilesetModule,
            AnimationsModule,
            AssetsModule,
            LocalizationModule,
            _rulesModule,
            new ValidationModuleViewModel(this),
        ];

        foreach (var module in Modules)
        {
            module.Dialogs = dialogs;
        }

        _selectedModule = Modules[0];
        Navigator = new DocumentNavigator(Modules, module => SelectedModule = module);
        LocalizationModule.Entry.OpenDocument = path => Navigator.Reveal(path);
        DefinitionModule.Navigator = path => Navigator.Reveal(path);
        TilesetModule.Usage.Used.OpenDocument = path => Navigator.Reveal(path);
        AssetsModule.Details.Used.OpenDocument = path => Navigator.Reveal(path);
        Checking = new ShellValidation(this, options);
        Modules.OfType<ValidationModuleViewModel>().Single().Follow(Checking);
        Playing = new ShellPlay(this, options, play);
        Assistant = new ShellAssistant(this, dialogs);
        Theme = new ShellTheme(options);

        UndoCommand = new RelayCommand(Undo, () => Session?.CanUndo == true);
        RedoCommand = new RelayCommand(Redo, () => Session?.CanRedo == true);
        RevertCommand = new AsyncRelayCommand(ConfirmRevertAsync, () => Session?.HasChanges == true, Fault("Revert"));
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

    /// <summary>The dialogs the window shows, or <see langword="null"/> when another port answers them.</summary>
    public AvaloniaEditorDialogs? DialogHost => Dialogs.Host;

    /// <summary>Opening, saving and the recent list.</summary>
    public ShellProjects Projects { get; }

    /// <summary>The import and removal of images and sounds.</summary>
    public ShellAssets Assets { get; }

    /// <summary>Validation, diagnostics and dirty state.</summary>
    public ShellValidation Checking { get; }

    /// <summary>Playing the game.</summary>
    public ShellPlay Playing { get; }

    /// <summary>The AI assistant connection.</summary>
    public ShellAssistant Assistant { get; }

    /// <summary>Dark or light.</summary>
    public ShellTheme Theme { get; }

    /// <summary>The way from a document to its module.</summary>
    internal DocumentNavigator Navigator { get; }

    internal IEditorDialogs Dialogs { get; }

    internal IProjectSession? Session { get; private set; }

    internal bool IsDisposed { get; private set; }

    /// <summary>The undo command.</summary>
    public RelayCommand UndoCommand { get; }

    /// <summary>The redo command.</summary>
    public RelayCommand RedoCommand { get; }

    /// <summary>The revert-all command.</summary>
    public AsyncRelayCommand RevertCommand { get; }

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

    /// <summary>Whether the Problems and Play log panel is open.</summary>
    public bool IsBottomPanelOpen
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    /// <summary>The tab of the bottom panel: 0 for problems, 1 for the play log.</summary>
    public int BottomTab
    {
        get;
        set
        {
            // A tab strip clears its selection while it is rebuilt.
            if (value >= 0 && SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsProblemsTab));
                IsBottomPanelOpen = true;
            }
        }
    }

    /// <summary>Whether the bottom panel shows the problems.</summary>
    public bool IsProblemsTab => BottomTab == 0;

    /// <summary>Whether a workspace is open.</summary>
    public bool IsWorkspaceOpen => Session is not null;

    /// <summary>The shell status line.</summary>
    public string StatusMessage
    {
        get;
        internal set => SetProperty(ref field, value);
    } = "Open a game folder to begin.";

    /// <summary>The selected navigation module.</summary>
    public EditorModuleViewModel? SelectedModule
    {
        get => _selectedModule;
        set => SetProperty(ref _selectedModule, value);
    }

    /// <summary>Edits one session, replacing the current one.</summary>
    /// <param name="session">The session; the shell disposes it.</param>
    /// <param name="title">What the title line says.</param>
    /// <param name="ct">The cancellation token.</param>
    public async Task ShowAsync(IProjectSession session, string title, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        Projects.ClearFolder();
        _images.Open(null);
        AttachSession(session);
        Checking.SetWorkspaceTitle(title);
        await Checking.ValidateAsync(ct).ConfigureAwait(true);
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
    }

    /// <summary>Stages one typed edit and starts a debounced background validation.</summary>
    /// <param name="edit">The edit to apply.</param>
    /// <param name="coalesceWithPrevious">
    /// When <see langword="true"/> and the edit continues a tile stroke, it joins the previous stroke's
    /// undo/redo group. Every applied edit is still part of the publish log.
    /// </param>
    public void ApplyEdit(WorkspaceEdit edit, bool coalesceWithPrevious = false)
    {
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

    private async Task ConfirmRevertAsync()
    {
        if (Session is not { HasChanges: true } session)
        {
            return;
        }

        DialogRow[] changed = [.. session.Diff().Changes.Select(change => Checking.RowFor(change.Path)).Distinct()];
        if (await Dialogs.ShowAsync(ChangeListDialog.Revert(changed, Projects.SavedAt)).ConfigureAwait(true))
        {
            Revert();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        Assistant.Dispose();
        Playing.Dispose();
        Checking.Dispose();
        MapModule.Objects.EditEventRequested -= OnEditEventRequested;
        MapModule.DetachSession();
        MapModule.Dispose();
        DefinitionModule.Dispose();
        TilesetModule.Dispose();
        AssetsModule.Dispose();
        AnimationsModule.Dispose();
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

    private void OnSessionStateChanged(object? sender, EventArgs e) => Checking.RefreshFromSession();

    private void OnEditEventRequested(ContentId<EventDefinition> id) => Navigator.Reveal(DocumentPath.Definition(id));

    internal void RaiseCommandStates()
    {
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
        RevertCommand.RaiseCanExecuteChanged();
        Checking.RaiseStates();
        Projects.RaiseStates();
        Playing.RaiseStates();
        Assistant.RaiseStates();
    }
}
