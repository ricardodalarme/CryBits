using CryBits.Content.Pipeline.Session;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Panels.Assets;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Localization;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Rules;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using CryBits.Editor.Services.Play;
using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace CryBits.Editor.ViewModels;

/// <summary>The shell view model: the open game, its edits, diagnostics and saving.</summary>
/// <remarks>
/// The shell owns one <see cref="IProjectSession"/> at a time. Validation runs through
/// <see cref="EditorValidationCoordinator"/>, so only the newest pass reaches the panel.
/// </remarks>
public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    private readonly IEditorDialogs _dialogs;
    private readonly EditorShellOptions _options;
    private readonly IEditorPlayService _play;
    private readonly SynchronizationContext? _uiContext;
    private readonly EditorAssetImageSource _images = new();
    private readonly EditorValidationCoordinator _validation = new();
    private readonly ObservableCollection<DiagnosticItemViewModel> _diagnostics = [];
    private readonly ObservableCollection<DiffItemViewModel> _diffChanges = [];
    private readonly MapEditorViewModel _mapModule;
    private readonly DefinitionEditorViewModel _definitionModule;
    private readonly TilesetEditorViewModel _tilesetModule;
    private readonly RulesEditorViewModel _rulesModule = new();
    private readonly AnimationsViewModel _animationsModule;
    private readonly LocalizationEditorViewModel _localizationModule;
    private ImmutableArray<Diagnostic> _workspaceDiagnostics = [];
    private IProjectSession? _session;
    private EditorModuleViewModel? _selectedModule;
    private DiagnosticItemViewModel? _selectedDiagnostic;
    private string _workspaceTitle = "No project open";
    private string _dirtySummary = "No project open";
    private string _validationSummary = "Not run";
    private string _statusMessage = "Open a game folder to begin.";
    private string _navigationTarget = string.Empty;
    private string _diffSummary = "No project open";
    private int _errorCount;
    private int _warningCount;
    private int _validationInFlight;
    private int _validationGeneration;
    private bool _isDirty;
    private bool _isValidating;
    private bool _isBusy;
    private bool _isBottomPanelOpen;
    private bool _disposed;

    /// <summary>Creates the shell view model.</summary>
    /// <param name="dialogs">The blocking interaction port.</param>
    /// <param name="options">The shell options.</param>
    /// <param name="play">The Play service, or <see langword="null"/> to create the real one.</param>
    public ShellViewModel(IEditorDialogs dialogs, EditorShellOptions options, IEditorPlayService? play = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(options);

        _dialogs = dialogs;
        _options = options;
        _play = play ?? new EditorPlayService(
            options.Play ?? new EditorPlayOptions(),
            new SystemPlayProcessRunner(),
            new EditorPlayGameBuilder());
        _uiContext = SynchronizationContext.Current;
        _play.Changed += OnPlayChanged;
        _mapModule = new MapEditorViewModel(_images)
        {
            Explorer = { BlankTile = EnsureBlankTile },
            Draft = { AssetName = _images.NameOf },
        };
        _mapModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        _mapModule.Objects.EditEventRequested += OnEditEventRequested;
        _definitionModule = new DefinitionEditorViewModel(
            _images.NameOf,
            assetThumbnail: id => _images.FileOf(id),
            images: _images,
            projectFolder: () => ProjectPath);
        _definitionModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        _definitionModule.EditStaged += OnModuleEditStaged;
        _tilesetModule = new TilesetEditorViewModel(_images);
        _tilesetModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        _tilesetModule.EditStaged += OnModuleEditStaged;
        _animationsModule = new AnimationsViewModel(_images) { ImportPictures = ImportPicturesAsync };
        _animationsModule.EditStaged += OnModuleEditStaged;
        _localizationModule = new LocalizationEditorViewModel();
        _localizationModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        _localizationModule.EditStaged += OnModuleEditStaged;
        AssetsModule = new AssetsViewModel(_images, ImportAssetAsync, RemoveAssetAsync);

        Modules =
        [
            _mapModule,
            _definitionModule,
            _tilesetModule,
            AssetsModule,
            _animationsModule,
            _localizationModule,
            _rulesModule,
            new ValidationModuleViewModel(this),
        ];

        _selectedModule = Modules[0];

        UndoCommand = new RelayCommand(Undo, () => _session?.CanUndo == true);
        RedoCommand = new RelayCommand(Redo, () => _session?.CanRedo == true);
        RevertCommand = new RelayCommand(Revert, () => _session?.HasChanges == true);
        ValidateCommand = new AsyncRelayCommand(
            () => ValidateAsync(),
            () => _session is not null && !IsBusy,
            Fault("Validate"));
        NavigateDiagnosticCommand = new RelayCommand(NavigateSelectedDiagnostic);
        InitializeProjectCommands();
        InitializePlayCommands();
        InitializeAssistantCommands();
    }

    /// <summary>The images and sounds of the open game.</summary>
    public AssetsViewModel AssetsModule { get; }

    /// <summary>The navigation modules in shell order.</summary>
    public IReadOnlyList<EditorModuleViewModel> Modules { get; }

    /// <summary>The validation diagnostics of the current draft.</summary>
    public ObservableCollection<DiagnosticItemViewModel> Diagnostics => _diagnostics;

    /// <summary>The document diff of the current draft.</summary>
    public ObservableCollection<DiffItemViewModel> DiffChanges => _diffChanges;

    /// <summary>The undo command.</summary>
    public RelayCommand UndoCommand { get; }

    /// <summary>The redo command.</summary>
    public RelayCommand RedoCommand { get; }

    /// <summary>The revert-all command.</summary>
    public RelayCommand RevertCommand { get; }

    /// <summary>The background validation command.</summary>
    public AsyncRelayCommand ValidateCommand { get; }

    /// <summary>The command that opens the selected diagnostic's source document.</summary>
    public RelayCommand NavigateDiagnosticCommand { get; }

    /// <summary>The workspace title line.</summary>
    public string WorkspaceTitle
    {
        get => _workspaceTitle;
        private set => SetProperty(ref _workspaceTitle, value);
    }

    /// <summary>The dirty-state summary.</summary>
    public string DirtySummary
    {
        get => _dirtySummary;
        private set => SetProperty(ref _dirtySummary, value);
    }

    /// <summary>Whether the draft has changes.</summary>
    public bool IsDirty
    {
        get => _isDirty;
        private set => SetProperty(ref _isDirty, value);
    }

    /// <summary>The validation summary line.</summary>
    public string ValidationSummary
    {
        get => _validationSummary;
        private set => SetProperty(ref _validationSummary, value);
    }

    /// <summary>The number of blocking diagnostics.</summary>
    public int ErrorCount
    {
        get => _errorCount;
        private set => SetProperty(ref _errorCount, value);
    }

    /// <summary>The number of warning diagnostics.</summary>
    public int WarningCount
    {
        get => _warningCount;
        private set => SetProperty(ref _warningCount, value);
    }

    /// <summary>Whether a validation pass is running.</summary>
    public bool IsValidating
    {
        get => _isValidating;
        private set => SetProperty(ref _isValidating, value);
    }

    /// <summary>Whether a workspace operation is running.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                AssetsModule.CanImport = !value;
                RaiseCommandStates();
            }
        }
    }

    /// <summary>Whether the collapsible Validation and Play output panel is open.</summary>
    public bool IsBottomPanelOpen
    {
        get => _isBottomPanelOpen;
        set => SetProperty(ref _isBottomPanelOpen, value);
    }

    /// <summary>Whether a workspace is open.</summary>
    public bool IsWorkspaceOpen => _session is not null;

    /// <summary>The shell status line.</summary>
    public string StatusMessage
    {
        get => _statusMessage;
        internal set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>The last document the author navigated to.</summary>
    public string NavigationTarget
    {
        get => _navigationTarget;
        private set => SetProperty(ref _navigationTarget, value);
    }

    /// <summary>The diff summary line.</summary>
    public string DiffSummary
    {
        get => _diffSummary;
        private set => SetProperty(ref _diffSummary, value);
    }

    /// <summary>The selected navigation module.</summary>
    public EditorModuleViewModel? SelectedModule
    {
        get => _selectedModule;
        set => SetProperty(ref _selectedModule, value);
    }

    /// <summary>The selected diagnostic.</summary>
    public DiagnosticItemViewModel? SelectedDiagnostic
    {
        get => _selectedDiagnostic;
        set
        {
            if (SetProperty(ref _selectedDiagnostic, value))
            {
                NavigateDiagnosticCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Edits one session, replacing the current one.</summary>
    /// <param name="session">The session; the shell disposes it.</param>
    /// <param name="title">What the title line says.</param>
    /// <param name="ct">The cancellation token.</param>
    public async Task ShowAsync(IProjectSession session, string title, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _folder = null;
        _images.Open(null);
        Attach(session);
        WorkspaceTitle = title;
        await ValidateAsync(ct).ConfigureAwait(true);
    }

    private void Attach(IProjectSession session)
    {
        _session?.Dispose();
        _session = session;
        session.StateChanged += OnSessionStateChanged;
        AssetsModule.Show(_folder?.Folder, session);
        _mapModule.AttachSession(session);
        _definitionModule.AttachSession(session);
        _tilesetModule.AttachSession(session);
        _animationsModule.AttachSession(session);
        _localizationModule.AttachSession(session);
        _rulesModule.AttachSession(session);
        RefreshFromSession();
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
        if (_session is null)
        {
            StatusMessage = "Open a workspace before editing.";
            return;
        }

        try
        {
            _session.Apply(edit, coalesceWithPrevious);
            StatusMessage = "Edit staged.";
        }
        catch (ArgumentException exception)
        {
            StatusMessage = exception.Message;
            return;
        }

        _ = ValidateAfterEditAsync();
    }

    /// <summary>Reverts the most recent edit.</summary>
    public void Undo()
    {
        if (_session is null || !_session.CanUndo)
        {
            return;
        }

        _session.Undo();
        StatusMessage = "Undo applied.";
        _ = ValidateAfterEditAsync();
    }

    /// <summary>Reapplies the most recently undone edit.</summary>
    public void Redo()
    {
        if (_session is null || !_session.CanRedo)
        {
            return;
        }

        _session.Redo();
        StatusMessage = "Redo applied.";
        _ = ValidateAfterEditAsync();
    }

    /// <summary>Removes every staged change.</summary>
    public void Revert()
    {
        if (_session is null || !_session.HasChanges)
        {
            return;
        }

        _session.RevertAll();
        StatusMessage = "All changes reverted.";
        _ = ValidateAfterEditAsync();
    }

    /// <summary>Runs validation on the current draft.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the newest result is published.</returns>
    public Task ValidateAsync(CancellationToken ct = default) => ValidateCoreAsync(TimeSpan.Zero, ct);

    private async Task ValidateCoreAsync(TimeSpan debounce, CancellationToken ct)
    {
        var session = _session;
        if (session is null)
        {
            ValidationSummary = "No project open";
            return;
        }

        _validationInFlight++;
        var generation = Interlocked.Increment(ref _validationGeneration);
        IsValidating = true;
        ValidationSummary = "Validating…";
        try
        {
            var result = await _validation.ValidateAsync(
                    token => session.ValidateAsync(token),
                    ct,
                    debounce)
                .ConfigureAwait(true);

            // A newer pass may have started after this one completed but before its continuation ran.
            // Only the newest request may touch the panel, so a finished stale pass is dropped.
            if (result is not null && generation == Volatile.Read(ref _validationGeneration))
            {
                ApplyValidationResult(session, result);
            }
        }
        catch (OperationCanceledException)
        {
            // A newer edit or the caller cancelled this pass; the newest pass owns the summary.
        }
        finally
        {
            _validationInFlight--;
            IsValidating = _validationInFlight > 0;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopAssistant();
        _play.Changed -= OnPlayChanged;
        _play.Dispose();
        _validation.Dispose();
        _mapModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _mapModule.Objects.EditEventRequested -= OnEditEventRequested;
        _mapModule.DetachSession();
        _mapModule.Dispose();
        _definitionModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _definitionModule.EditStaged -= OnModuleEditStaged;
        _definitionModule.Dispose();
        _tilesetModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _tilesetModule.EditStaged -= OnModuleEditStaged;
        _tilesetModule.Dispose();
        _animationsModule.EditStaged -= OnModuleEditStaged;
        _animationsModule.DetachSession();
        _localizationModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _localizationModule.EditStaged -= OnModuleEditStaged;
        _localizationModule.Dispose();
        if (_session is not null)
        {
            _session.StateChanged -= OnSessionStateChanged;
            _session.Dispose();
            _session = null;
        }
    }

    private Action<Exception> Fault(string operation) =>
        exception => StatusMessage = FormattableString.Invariant($"{operation} failed: {exception.Message}");

    private void OnSessionStateChanged(object? sender, EventArgs e) => RefreshFromSession();

    private void RefreshFromSession()
    {
        var session = _session;
        if (session is null)
        {
            WorkspaceTitle = "No project open";
            DirtySummary = "No project open";
            DiffSummary = "No project open";
            IsDirty = false;
            _workspaceDiagnostics = [];
            _diagnostics.Clear();
            _diffChanges.Clear();
            RaiseCommandStates();
            return;
        }

        IsDirty = session.HasChanges;
        DirtySummary = session.HasChanges
            ? FormattableString.Invariant($"{session.DirtyDocuments.Count} dirty document(s)")
            : "Clean";

        var diff = session.Diff();
        _diffChanges.Clear();
        foreach (var change in diff.Changes)
        {
            _diffChanges.Add(new DiffItemViewModel(
                change.Path,
                change.Kind.ToString(),
                ShortHash(change.Before),
                ShortHash(change.After)));
        }

        DiffSummary = diff.HasChanges
            ? FormattableString.Invariant($"{diff.Changes.Length} document(s) changed")
            : "No document changes";
        RaiseCommandStates();
    }

    private void ApplyValidationResult(IProjectSession session, WorkspaceValidationResult result)
    {
        if (!ReferenceEquals(_session, session))
        {
            return;
        }

        ApplyDiagnostics(result.Diagnostics);
    }

    private void ApplyDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        _workspaceDiagnostics = [.. diagnostics];
        RefreshDiagnostics();
    }

    private void OnModuleDiagnosticsChanged(object? sender, EventArgs e) => RefreshDiagnostics();

    private void OnModuleEditStaged(object? sender, EventArgs e) => _ = ValidateAfterEditAsync();

    private void RefreshDiagnostics()
    {
        ImmutableArray<Diagnostic> combined = _workspaceDiagnostics
            .AddRange(_mapModule.EditorDiagnostics)
            .AddRange(_definitionModule.EditorDiagnostics)
            .AddRange(_tilesetModule.EditorDiagnostics)
            .AddRange(_localizationModule.EditorDiagnostics);
        ShowDiagnostics(combined);
        ErrorCount = combined.Count(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        WarningCount = combined.Count(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning);
        ValidationSummary = ErrorCount > 0
            ? FormattableString.Invariant($"{ErrorCount} error(s) · {WarningCount} warning(s)")
            : WarningCount > 0
                ? FormattableString.Invariant($"Valid · {WarningCount} warning(s)")
                : "Valid";
    }

    private void ShowDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        _diagnostics.Clear();
        foreach (var diagnostic in diagnostics)
        {
            var session = _session;
            // The session does not know the localization editor's own sources, so ask that editor first.
            DocumentPath? target =
                _localizationModule.TryResolveDiagnostic(diagnostic, out var localizationPath) ? localizationPath
                : session is not null && session.TryResolveDiagnostic(diagnostic, out var sessionPath) ? sessionPath
                : null;
            _diagnostics.Add(new DiagnosticItemViewModel(diagnostic, target, NavigateToDiagnostic));
        }
    }

    private void OnEditEventRequested(ContentId<EventDefinition> id)
    {
        var path = DocumentPath.Definition(id);
        SelectedModule = Modules.FirstOrDefault(module =>
            string.Equals(module.Id, ModuleFor(path), StringComparison.Ordinal)) ?? SelectedModule;
        _ = _definitionModule.Select(path);
    }

    private void NavigateToDiagnostic(DiagnosticItemViewModel item)
    {
        if (item.Target is not { } path)
        {
            StatusMessage = "This diagnostic has no editable source.";
            return;
        }

        var moduleId = ModuleFor(path);
        var module = Modules.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, moduleId, StringComparison.Ordinal));
        if (module is not null)
        {
            SelectedModule = module;
        }

        switch (path.Kind)
        {
            case DocumentKind.Definition when path.Type == ContentType.Of<TilesetDefinition>():
                _tilesetModule.Select(path);
                break;
            case DocumentKind.Definition:
                _definitionModule.Select(path);
                break;
            case DocumentKind.Localization:
                _localizationModule.Select(path);
                break;
        }

        NavigationTarget = path.ToString();
        StatusMessage = FormattableString.Invariant($"Navigate to {path}.");
    }

    private void NavigateSelectedDiagnostic()
    {
        if (SelectedDiagnostic is { } item)
        {
            NavigateToDiagnostic(item);
        }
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

    private static string? ShortHash(ContentHash? hash) =>
        hash is { } value ? value.ToHex()[..8] : null;

    private async Task ValidateAfterEditAsync()
    {
        try
        {
            await ValidateCoreAsync(_options.ValidationDebounce, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            StatusMessage = FormattableString.Invariant($"Validation failed: {exception.Message}");
        }
    }

    private void RaiseCommandStates()
    {
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
        RevertCommand.RaiseCanExecuteChanged();
        ValidateCommand.RaiseCanExecuteChanged();
        NewProjectCommand.RaiseCanExecuteChanged();
        OpenProjectCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        PlayCommand.RaiseCanExecuteChanged();
        StopPlayCommand.RaiseCanExecuteChanged();
        ToggleAssistantCommand.RaiseCanExecuteChanged();
        StopAssistantCommand.RaiseCanExecuteChanged();
    }
}
