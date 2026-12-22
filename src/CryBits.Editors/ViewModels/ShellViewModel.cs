using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Content.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editors.Modules.Definitions;
using CryBits.Editors.Modules.Localization;
using CryBits.Editors.Modules.Maps;
using CryBits.Editors.Modules.Rules;
using CryBits.Editors.Modules.Tilesets;
using CryBits.Editors.Rendering;
using CryBits.Editors.Services;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;

namespace CryBits.Editors.ViewModels;

/// <summary>
/// The shell view model: workspace lifecycle, typed edits, diagnostics, and the publish workflow.
/// </summary>
/// <remarks>
/// <para>
/// The shell owns exactly one <see cref="IEditorWorkspaceSession"/> at a time and disposes it before
/// opening another. It never mutates a catalog directly: every edit is a typed command applied through
/// the session.
/// </para>
/// <para>
/// Validation runs through <see cref="EditorValidationCoordinator"/>, so a newer edit cancels the older
/// pass and only the newest diagnostics reach the panel. The shell also records its own validation
/// generation and applies a result only while it is still the newest request it started, so a pass that
/// finished just before a newer edit can never overwrite the panel even briefly. Publishing is
/// deliberately separate from promotion: a publish stores a validated revision, and only an explicit
/// promote or rollback changes what is live.
/// </para>
/// </remarks>
public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    private readonly IEditorWorkspaceSessionFactory _sessionFactory;
    private readonly IEditorDialogs _dialogs;
    private readonly EditorShellOptions _options;
    private readonly IAssetPayloadStore _assetPayloads;
    private readonly EditorAssetImageSource _images = new();
    private readonly EditorValidationCoordinator _validation = new();
    private readonly ObservableCollection<DiagnosticItemViewModel> _diagnostics = [];
    private readonly ObservableCollection<DiffItemViewModel> _diffChanges = [];
    private readonly ObservableCollection<EditorRevisionRecord> _revisions = [];
    private readonly MapEditorViewModel _mapModule;
    private readonly DefinitionEditorViewModel _definitionModule;
    private readonly TilesetEditorViewModel _tilesetModule;
    private readonly RulesEditorViewModel _rulesModule = new();
    private readonly LocalizationEditorViewModel _localizationModule;
    private ImmutableArray<Diagnostic> _workspaceDiagnostics = [];
    private IEditorWorkspaceSession? _session;
    private EditorModuleViewModel? _selectedModule;
    private DiagnosticItemViewModel? _selectedDiagnostic;
    private EditorRevisionRecord? _selectedRevision;
    private string _revisionInput = string.Empty;
    private string _workspaceTitle = "No workspace open";
    private string _baseRevisionText = "—";
    private string _draftRevisionText = "—";
    private string _parentRevisionText = "—";
    private string _dirtySummary = "No workspace open";
    private string _validationSummary = "Not run";
    private string _statusMessage = "Open a base revision to begin.";
    private string _navigationTarget = string.Empty;
    private string _diffSummary = "No workspace open";
    private string _lastPublishedRevision = "—";
    private string _validationReportIdentity = "—";
    private string _assetUploadSummary = "Assets: not published yet";
    private int _errorCount;
    private int _warningCount;
    private int _validationInFlight;
    private int _validationGeneration;
    private bool _isDirty;
    private bool _isValidating;
    private bool _isBusy;
    private bool _disposed;

    /// <summary>Creates the shell view model.</summary>
    /// <param name="sessionFactory">The workspace session factory.</param>
    /// <param name="dialogs">The blocking dialog port.</param>
    /// <param name="options">The shell options.</param>
    /// <param name="assetPayloads">
    /// The editor payload store shared with the workspace session factory. The composition root owns the
    /// single instance, so an import registers its bytes in exactly the store publish uploads from.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public ShellViewModel(
        IEditorWorkspaceSessionFactory sessionFactory,
        IEditorDialogs dialogs,
        EditorShellOptions options,
        IAssetPayloadStore assetPayloads)
    {
        ArgumentNullException.ThrowIfNull(sessionFactory);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(assetPayloads);

        _sessionFactory = sessionFactory;
        _dialogs = dialogs;
        _options = options;
        var payloads = assetPayloads;
        _assetPayloads = assetPayloads;
        _mapModule = new MapEditorViewModel(_images);
        _mapModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        _definitionModule = new DefinitionEditorViewModel();
        _definitionModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        _definitionModule.EditStaged += OnModuleEditStaged;
        _tilesetModule = new TilesetEditorViewModel(payloads);
        _tilesetModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        _tilesetModule.EditStaged += OnModuleEditStaged;
        _localizationModule = new LocalizationEditorViewModel();
        _localizationModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        _localizationModule.EditStaged += OnModuleEditStaged;
        RevisionInput = options.InitialBaseRevision.IsEmpty
            ? string.Empty
            : options.InitialBaseRevision.Value.ToString("D", CultureInfo.InvariantCulture);

        Modules =
        [
            _mapModule,
            _definitionModule,
            _tilesetModule,
            _localizationModule,
            _rulesModule,
            new ValidationModuleViewModel(this),
            new PublishModuleViewModel(this),
        ];

        _selectedModule = Modules[0];

        OpenWorkspaceCommand = new AsyncRelayCommand(
            () => OpenFromInputAsync(),
            () => !IsBusy,
            Fault("Open workspace"));
        UndoCommand = new RelayCommand(Undo, () => _session?.CanUndo == true);
        RedoCommand = new RelayCommand(Redo, () => _session?.CanRedo == true);
        RevertCommand = new RelayCommand(Revert, () => _session?.HasChanges == true);
        ValidateCommand = new AsyncRelayCommand(
            () => ValidateAsync(),
            () => _session is not null && !IsBusy,
            Fault("Validate"));
        PublishCommand = new AsyncRelayCommand(
            () => PublishAsync(),
            () => _folder is null && _session?.HasChanges == true && !IsBusy,
            Fault("Publish"));
        PromoteCommand = new AsyncRelayCommand(
            () => PromoteAsync(),
            () => SelectedRevision is not null && !IsBusy,
            Fault("Promote"));
        RollbackCommand = new AsyncRelayCommand(
            () => RollbackAsync(),
            () => SelectedRevision is not null && !IsBusy,
            Fault("Rollback"));
        RefreshRevisionsCommand = new AsyncRelayCommand(
            () => RefreshRevisionsAsync(),
            () => _session is not null && !IsBusy,
            Fault("Refresh revisions"));
        NavigateDiagnosticCommand = new RelayCommand(NavigateSelectedDiagnostic);
        InitializeProjectCommands();
    }

    /// <summary>The navigation modules in shell order.</summary>
    public IReadOnlyList<EditorModuleViewModel> Modules { get; }

    /// <summary>The validation diagnostics of the current draft.</summary>
    public ObservableCollection<DiagnosticItemViewModel> Diagnostics => _diagnostics;

    /// <summary>The document diff of the current draft.</summary>
    public ObservableCollection<DiffItemViewModel> DiffChanges => _diffChanges;

    /// <summary>The recent revisions reported by the content service.</summary>
    public ObservableCollection<EditorRevisionRecord> Revisions => _revisions;

    /// <summary>The open-workspace command.</summary>
    public AsyncRelayCommand OpenWorkspaceCommand { get; }

    /// <summary>The undo command.</summary>
    public RelayCommand UndoCommand { get; }

    /// <summary>The redo command.</summary>
    public RelayCommand RedoCommand { get; }

    /// <summary>The revert-all command.</summary>
    public RelayCommand RevertCommand { get; }

    /// <summary>The background validation command.</summary>
    public AsyncRelayCommand ValidateCommand { get; }

    /// <summary>The publish command.</summary>
    public AsyncRelayCommand PublishCommand { get; }

    /// <summary>The promote command.</summary>
    public AsyncRelayCommand PromoteCommand { get; }

    /// <summary>The rollback command.</summary>
    public AsyncRelayCommand RollbackCommand { get; }

    /// <summary>The revision-list refresh command.</summary>
    public AsyncRelayCommand RefreshRevisionsCommand { get; }

    /// <summary>The command that opens the selected diagnostic's source document.</summary>
    public RelayCommand NavigateDiagnosticCommand { get; }

    /// <summary>The revision text the author can open.</summary>
    public string RevisionInput
    {
        get => _revisionInput;
        set => SetProperty(ref _revisionInput, value);
    }

    /// <summary>The workspace title line.</summary>
    public string WorkspaceTitle
    {
        get => _workspaceTitle;
        private set => SetProperty(ref _workspaceTitle, value);
    }

    /// <summary>The base revision text.</summary>
    public string BaseRevisionText
    {
        get => _baseRevisionText;
        private set => SetProperty(ref _baseRevisionText, value);
    }

    /// <summary>The draft revision text.</summary>
    public string DraftRevisionText
    {
        get => _draftRevisionText;
        private set => SetProperty(ref _draftRevisionText, value);
    }

    /// <summary>The parent revision text.</summary>
    public string ParentRevisionText
    {
        get => _parentRevisionText;
        private set => SetProperty(ref _parentRevisionText, value);
    }

    /// <summary>The audit identity displayed by the shell.</summary>
    public string AuditIdentity => _options.AuditIdentity;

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
                RaiseCommandStates();
            }
        }
    }

    /// <summary>Whether a workspace is open.</summary>
    public bool IsWorkspaceOpen => _session is not null;

    /// <summary>The shell status line.</summary>
    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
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

    /// <summary>The last published revision text.</summary>
    public string LastPublishedRevision
    {
        get => _lastPublishedRevision;
        private set => SetProperty(ref _lastPublishedRevision, value);
    }

    /// <summary>The validation report identity of the last publish or promotion.</summary>
    public string ValidationReportIdentity
    {
        get => _validationReportIdentity;
        private set => SetProperty(ref _validationReportIdentity, value);
    }

    /// <summary>The per-asset upload summary of the last publish attempt.</summary>
    public string AssetUploadSummary
    {
        get => _assetUploadSummary;
        private set => SetProperty(ref _assetUploadSummary, value);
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

    /// <summary>The selected revision for promotion or rollback.</summary>
    public EditorRevisionRecord? SelectedRevision
    {
        get => _selectedRevision;
        set
        {
            if (SetProperty(ref _selectedRevision, value))
            {
                PromoteCommand.RaiseCanExecuteChanged();
                RollbackCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Opens a workspace at a base revision.</summary>
    /// <param name="baseRevision">The revision to open, or <see cref="ContentRevision.Empty"/> for live.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the workspace is open and validated.</returns>
    public async Task OpenAsync(ContentRevision baseRevision, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsBusy = true;
        StatusMessage = "Opening workspace…";
        try
        {
            var session = await _sessionFactory.OpenAsync(baseRevision, ct).ConfigureAwait(true);
            _folder = null;
            _images.Open(null);
            Attach(session);

            RevisionInput = baseRevision.IsEmpty
                ? string.Empty
                : baseRevision.Value.ToString("D", CultureInfo.InvariantCulture);
            WorkspaceTitle = baseRevision.IsEmpty
                ? "Content workspace · live"
                : FormattableString.Invariant($"Content workspace · base {Short(baseRevision)}");
            ParentRevisionText = baseRevision.IsEmpty ? "—" : baseRevision.Value.ToString("D", CultureInfo.InvariantCulture);
            StatusMessage = "Workspace opened. Validation is running.";
            RaiseCommandStates();

            await ValidateAsync(ct).ConfigureAwait(true);
        }
        catch (EditorContentServiceException exception)
        {
            StatusMessage = FormattableString.Invariant($"Open failed ({exception.ErrorCode}): {exception.Message}");
            await _dialogs
                .ShowBlockingErrorAsync("Cannot open workspace", StatusMessage, ct)
                .ConfigureAwait(true);
        }
        catch (EditorContentConflictException exception)
        {
            StatusMessage = exception.Message;
            await _dialogs
                .ShowBlockingErrorAsync("Stale workspace", StatusMessage, ct)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Workspace open cancelled.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Attach(IEditorWorkspaceSession session)
    {
        _session?.Dispose();
        _session = session;
        session.StateChanged += OnSessionStateChanged;
        _mapModule.AttachSession(session);
        _definitionModule.AttachSession(session);
        _tilesetModule.AttachSession(session);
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
            ValidationSummary = "No workspace open";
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

    /// <summary>Publishes the current draft: validate, then store a validated revision.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the publish attempt finished.</returns>
    public async Task PublishAsync(CancellationToken ct = default)
    {
        var session = _session;
        if (session is null)
        {
            StatusMessage = "Open a workspace before publishing.";
            return;
        }

        IsBusy = true;
        StatusMessage = "Publishing…";
        try
        {
            var result = await session.PublishAsync(ct).ConfigureAwait(true);
            RefreshFromSession();

            switch (result.Outcome)
            {
                case EditorPublishOutcome.Conflict:
                    StatusMessage = result.Message;
                    await _dialogs
                        .ShowBlockingErrorAsync(
                            "Stale workspace",
                            FormattableString.Invariant(
                                $"{result.Message}{Environment.NewLine}{Environment.NewLine}Reopen the workspace at the live revision before publishing again."),
                            ct)
                        .ConfigureAwait(true);
                    break;
                case EditorPublishOutcome.ValidationBlocked:
                    ApplyDiagnostics(result.Diagnostics);
                    StatusMessage = result.Message;
                    break;
                case EditorPublishOutcome.Failed:
                    StatusMessage = result.Message;
                    await _dialogs
                        .ShowBlockingErrorAsync("Publish failed", result.Message, ct)
                        .ConfigureAwait(true);
                    break;
                case EditorPublishOutcome.AssetUploadFailed:
                    AssetUploadSummary = DescribeUploads(result.AssetUploads);
                    StatusMessage = result.Message;
                    await _dialogs
                        .ShowBlockingErrorAsync(
                            "Asset upload failed",
                            FormattableString.Invariant(
                                $"{result.Message}{Environment.NewLine}{Environment.NewLine}{DescribeUploads(result.AssetUploads)}"),
                            ct)
                        .ConfigureAwait(true);
                    break;
                case EditorPublishOutcome.NothingToPublish:
                case EditorPublishOutcome.Busy:
                    StatusMessage = result.Message;
                    break;
                default:
                    AssetUploadSummary = DescribeUploads(result.AssetUploads);
                    LastPublishedRevision = result.Revision?.DisplayText ?? "—";
                    ParentRevisionText = result.Revision is { } published &&
                        !published.ParentRevision.IsEmpty
                            ? published.ParentRevision.Value.ToString("D", CultureInfo.InvariantCulture)
                            : ParentRevisionText;
                    ValidationReportIdentity = string.IsNullOrEmpty(result.Revision?.ValidationReportHash)
                        ? "—"
                        : result.Revision.ValidationReportHash;
                    ApplyDiagnostics(result.Diagnostics);
                    StatusMessage = result.Message;
                    await RefreshRevisionsAsync(ct).ConfigureAwait(true);
                    break;
            }
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    /// <summary>Promotes the selected validated revision to live.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the operation finished.</returns>
    public async Task PromoteAsync(CancellationToken ct = default)
    {
        var session = _session;
        var revision = SelectedRevision;
        if (session is null || revision is null)
        {
            StatusMessage = "Select a revision to promote.";
            return;
        }

        var confirmation = await _dialogs
            .ConfirmAsync(
                "Promote revision",
                FormattableString.Invariant(
                    $"Promote revision {revision.Revision.Value:D} to live?{Environment.NewLine}Validation report: {revision.ValidationReportHash}"),
                ct)
            .ConfigureAwait(true);
        if (!confirmation)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await session.PromoteAsync(revision.Revision, ct).ConfigureAwait(true);
            StatusMessage = result.Message;
            ValidationReportIdentity = result.Revision?.ValidationReportHash is { Length: > 0 } hash
                ? hash
                : ValidationReportIdentity;
            await RefreshRevisionsAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    /// <summary>Rolls back to the selected previous revision.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the operation finished.</returns>
    public async Task RollbackAsync(CancellationToken ct = default)
    {
        var session = _session;
        var revision = SelectedRevision;
        if (session is null || revision is null)
        {
            StatusMessage = "Select a revision to roll back to.";
            return;
        }

        var confirmation = await _dialogs
            .ConfirmAsync(
                "Roll back",
                FormattableString.Invariant(
                    $"Make revision {revision.Revision.Value:D} live again?{Environment.NewLine}The content service records the rollback in the audit log."),
                ct)
            .ConfigureAwait(true);
        if (!confirmation)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await session.RollbackAsync(revision.Revision, ct).ConfigureAwait(true);
            StatusMessage = result.Message;
            await RefreshRevisionsAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    /// <summary>Refreshes the revision list from the content service.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the list is refreshed.</returns>
    public async Task RefreshRevisionsAsync(CancellationToken ct = default)
    {
        var session = _session;
        if (session is null)
        {
            return;
        }

        try
        {
            var revisions = await session.ListRevisionsAsync(50, ct).ConfigureAwait(true);
            _revisions.Clear();
            foreach (var revision in revisions)
            {
                _revisions.Add(revision);
            }
        }
        catch (EditorContentServiceException exception)
        {
            StatusMessage = FormattableString.Invariant(
                $"Revision list failed ({exception.ErrorCode}): {exception.Message}");
        }
        catch (EditorContentConflictException exception)
        {
            StatusMessage = exception.Message;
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
        _validation.Dispose();
        _mapModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _mapModule.DetachSession();
        _mapModule.Dispose();
        _definitionModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _definitionModule.EditStaged -= OnModuleEditStaged;
        _definitionModule.Dispose();
        _tilesetModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _tilesetModule.EditStaged -= OnModuleEditStaged;
        _tilesetModule.Dispose();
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

    private static string Short(ContentRevision revision) =>
        revision.IsEmpty ? "live" : revision.Value.ToString("D", CultureInfo.InvariantCulture)[..8];

    private Action<Exception> Fault(string operation) =>
        exception => StatusMessage = FormattableString.Invariant($"{operation} failed: {exception.Message}");

    private async Task OpenFromInputAsync()
    {
        var input = RevisionInput.Trim();
        ContentRevision revision;
        if (input.Length == 0)
        {
            revision = ContentRevision.Empty;
        }
        else if (Guid.TryParse(input, out var id))
        {
            revision = new ContentRevision(id);
        }
        else
        {
            StatusMessage = "The base revision must be empty (live) or a canonical revision UUID.";
            return;
        }

        await OpenAsync(revision).ConfigureAwait(true);
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => RefreshFromSession();

    private void RefreshFromSession()
    {
        var session = _session;
        if (session is null)
        {
            WorkspaceTitle = "No workspace open";
            BaseRevisionText = "—";
            DraftRevisionText = "—";
            ParentRevisionText = "—";
            DirtySummary = "No workspace open";
            DiffSummary = "No workspace open";
            IsDirty = false;
            _workspaceDiagnostics = [];
            _diagnostics.Clear();
            _diffChanges.Clear();
            RaiseCommandStates();
            return;
        }

        BaseRevisionText = session.BaseRevision.IsEmpty
            ? "live (none)"
            : session.BaseRevision.Value.ToString("D", CultureInfo.InvariantCulture);
        DraftRevisionText = session.BaseRevision.IsEmpty
            ? "new revision (local)"
            : session.DraftRevision.IsEmpty
                ? "none"
                : session.DraftRevision.Value.ToString("D", CultureInfo.InvariantCulture);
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

    private void ApplyValidationResult(IEditorWorkspaceSession session, WorkspaceValidationResult result)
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
            case DocumentKind.Definition when path.DefinitionKind == DefinitionKind.Tileset:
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
            DocumentKind.Definition when path.DefinitionKind == DefinitionKind.Tileset => "tilesets",
            DocumentKind.Definition => "definitions",
            DocumentKind.Map or DocumentKind.MapChunk => "maps",
            DocumentKind.Localization => "localization",
            _ => "validation",
        };

    private static string DescribeUploads(ImmutableArray<AssetUploadOutcome> uploads)
    {
        if (uploads.IsDefaultOrEmpty)
        {
            return "Assets: no payloads were uploaded.";
        }

        var report = new AssetUploadReport(uploads);
        return report.Failures.Length == 0
            ? FormattableString.Invariant($"Assets: {report.Summary}")
            : FormattableString.Invariant($"Assets: {report.Summary}{Environment.NewLine}{report.DescribeFailures()}");
    }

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
        PublishCommand.RaiseCanExecuteChanged();
        PromoteCommand.RaiseCanExecuteChanged();
        RollbackCommand.RaiseCanExecuteChanged();
        RefreshRevisionsCommand.RaiseCanExecuteChanged();
        OpenWorkspaceCommand.RaiseCanExecuteChanged();
        NewProjectCommand.RaiseCanExecuteChanged();
        OpenProjectCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
    }
}
