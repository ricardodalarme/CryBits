using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Panels.Assets;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Localization;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Rules;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Panels.Validation;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Ui.Dialogs.Picking;
using CryBits.Editor.Ui.Navigation;

namespace CryBits.Editor.Panels.Shell;

/// <summary>
/// The workspace of one open project: its panels, edits, validation and commands.
/// </summary>
/// <remarks>
/// Saving, checking and navigation, playing, and the assistant each live in their own class; the
/// workspace forwards their public surface to the window. Another project gets another workspace.
/// </remarks>
public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    private readonly EditorViewModel _editor;
    private readonly EditorAssetImageSource _images = new();
    private readonly RulesEditorViewModel _rulesModule;
    private EditorModuleViewModel? _selectedModule;

    /// <summary>Creates the workspace of one open project.</summary>
    /// <param name="editor">The editor showing it.</param>
    /// <param name="session">The session; the workspace disposes it.</param>
    /// <param name="folder">The game folder, or <see langword="null"/> for a session without one.</param>
    /// <param name="title">What the title line says.</param>
    internal ShellViewModel(EditorViewModel editor, IProjectSession session, ProjectFolderStore? folder, string title)
    {
        _editor = editor;
        Session = session;
        var dialogs = editor.Dialogs;
        Dialogs = dialogs;
        _images.Open(folder?.Folder.Path);
        dialogs.Tiles = new TileSource(() => Session.TryGetDraftSnapshot(out var draft) ? draft : null, _images);
        Projects = new ShellProjects(this, editor, _images, folder);
        Assets = new ShellAssets(this, dialogs, _images);
        MapModule = new MapEditorViewModel(session, _images)
        {
            Explorer = { BlankTile = Assets.EnsureBlankTile },
            Draft = { AssetName = _images.NameOf },
        };
        MapModule.Objects.EditEventRequested += OnEditEventRequested;
        DefinitionModule = new DefinitionEditorViewModel(
            session,
            _images.NameOf,
            assetThumbnail: id => _images.FileOf(id),
            images: _images,
            projectFolder: () => Projects.ProjectPath,
            kinds: editor.Kinds
        );
        TilesetModule = new TilesetEditorViewModel(session, _images);
        AnimationsModule = new AnimationsViewModel(session, _images)
        {
            ImportPictures = Assets.ImportPicturesAsync,
            AddSheet = () => AssetsModule!.ImportAsync([], "Characters"),
        };
        LocalizationModule = new LocalizationEditorViewModel(session);
        _rulesModule = new RulesEditorViewModel(session);
        AssetsModule = new AssetsViewModel(_images, Assets.ImportAssetAsync, Assets.RemoveAssetAsync, editor.Audio);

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
        Checking = new ShellValidation(this, editor.Options);
        Modules.OfType<ValidationModuleViewModel>().Single().Follow(Checking);
        Playing = new ShellPlay(this, editor.Play);
        Assistant = new ShellAssistant(this, editor);

        UndoCommand = new RelayCommand(Undo, () => Session.CanUndo);
        RedoCommand = new RelayCommand(Redo, () => Session.CanRedo);
        RevertCommand = new AsyncRelayCommand(ConfirmRevertAsync, () => Session.HasChanges, Fault("Revert"));

        session.StateChanged += OnSessionStateChanged;
        AssetsModule.Show(folder?.Folder, session);
        Checking.SetWorkspaceTitle(title);
        Checking.RefreshFromSession();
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

    /// <summary>Saving the project, and leaving it for another.</summary>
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
    public ShellTheme Theme => _editor.Theme;

    /// <summary>The way from a document to its module.</summary>
    internal DocumentNavigator Navigator { get; }

    internal IEditorDialogs Dialogs { get; }

    internal IProjectSession Session { get; private set; }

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

    /// <summary>The shell status line.</summary>
    public string StatusMessage
    {
        get;
        internal set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>The selected navigation module.</summary>
    public EditorModuleViewModel? SelectedModule
    {
        get => _selectedModule;
        set => SetProperty(ref _selectedModule, value);
    }

    /// <summary>Follows the project as it was read again from its folder.</summary>
    internal void AttachSession(IProjectSession session)
    {
        Session.StateChanged -= OnSessionStateChanged;
        Session.Dispose();
        Session = session;
        session.StateChanged += OnSessionStateChanged;
        AssetsModule.Show(Projects.Folder?.Folder, session);
        foreach (var module in Modules)
        {
            module.AttachSession(session);
        }

        Checking.RefreshFromSession();
    }

    /// <summary>Stages one typed edit and starts a debounced background validation.</summary>
    /// <param name="edit">The edit to apply.</param>
    /// <param name="coalesceWithPrevious">
    /// When <see langword="true"/> and the edit continues a tile stroke, it joins the previous stroke's
    /// undo/redo group. Every applied edit is still part of the publish log.
    /// </param>
    public void ApplyEdit(WorkspaceEdit edit, bool coalesceWithPrevious = false)
    {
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
        if (!Session.CanUndo)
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
        if (!Session.CanRedo)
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
        if (!Session.HasChanges)
        {
            return;
        }

        Session.RevertAll();
        StatusMessage = "All changes reverted.";
        _ = Checking.ValidateAfterEditAsync();
    }

    private async Task ConfirmRevertAsync()
    {
        if (!Session.HasChanges)
        {
            return;
        }

        DialogRow[] changed = [.. Session.Diff().Changes.Select(change => Checking.RowFor(change.Path)).Distinct()];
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
        Session.StateChanged -= OnSessionStateChanged;
        MapModule.Dispose();
        DefinitionModule.Dispose();
        TilesetModule.Dispose();
        AssetsModule.Dispose();
        AnimationsModule.Dispose();
        LocalizationModule.Dispose();
        Session.Dispose();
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
