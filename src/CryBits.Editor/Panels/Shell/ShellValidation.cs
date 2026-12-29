using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Panels.Shell;

/// <summary>Checking the open project: validation, diagnostics, navigation and dirty state.</summary>
public sealed class ShellValidation : ViewModelBase, IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly EditorShellOptions _options;
    private readonly EditorValidationCoordinator _validation = new();
    private ImmutableArray<Diagnostic> _workspaceDiagnostics = [];
    private int _validationInFlight;
    private int _validationGeneration;
    private bool _disposed;

    internal ShellValidation(ShellViewModel shell, EditorShellOptions options)
    {
        _shell = shell;
        _options = options;
        shell.MapModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        shell.DefinitionModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        shell.DefinitionModule.EditStaged += OnModuleEditStaged;
        shell.TilesetModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        shell.TilesetModule.EditStaged += OnModuleEditStaged;
        shell.AnimationsModule.EditStaged += OnModuleEditStaged;
        shell.LocalizationModule.DiagnosticsChanged += OnModuleDiagnosticsChanged;
        shell.LocalizationModule.EditStaged += OnModuleEditStaged;

        ValidateCommand = new AsyncRelayCommand(
            () => ValidateAsync(),
            () => shell.Session is not null && !shell.IsBusy,
            shell.Fault("Validate")
        );
        NavigateDiagnosticCommand = new RelayCommand(NavigateSelectedDiagnostic);
    }

    /// <summary>The validation diagnostics of the current draft.</summary>
    public ObservableCollection<DiagnosticItemViewModel> Diagnostics { get; } = [];

    /// <summary>The document diff of the current draft.</summary>
    public ObservableCollection<DiffItemViewModel> DiffChanges { get; } = [];

    /// <summary>The background validation command.</summary>
    public AsyncRelayCommand ValidateCommand { get; }

    /// <summary>The command that opens the selected diagnostic's source document.</summary>
    public RelayCommand NavigateDiagnosticCommand { get; }

    /// <summary>The workspace title line.</summary>
    public string WorkspaceTitle
    {
        get;
        private set => SetProperty(ref field, value);
    } = "No project open";

    /// <summary>The dirty-state summary.</summary>
    public string DirtySummary
    {
        get;
        private set => SetProperty(ref field, value);
    } = "No project open";

    /// <summary>Whether the draft has changes.</summary>
    public bool IsDirty
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The validation summary line.</summary>
    public string ValidationSummary
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Not run";

    /// <summary>The number of blocking diagnostics.</summary>
    public int ErrorCount
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The number of warning diagnostics.</summary>
    public int WarningCount
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Whether a validation pass is running.</summary>
    public bool IsValidating
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The last document the author navigated to.</summary>
    public string NavigationTarget
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>The diff summary line.</summary>
    public string DiffSummary
    {
        get;
        private set => SetProperty(ref field, value);
    } = "No project open";

    /// <summary>The selected diagnostic.</summary>
    public DiagnosticItemViewModel? SelectedDiagnostic
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                NavigateDiagnosticCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Sets the title shown for the open project.</summary>
    /// <param name="title">The title line.</param>
    internal void SetWorkspaceTitle(string title) => WorkspaceTitle = title;

    /// <summary>Runs validation on the current draft.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the newest result is published.</returns>
    public Task ValidateAsync(CancellationToken ct = default) => ValidateCoreAsync(TimeSpan.Zero, ct);

    /// <summary>Rebuilds the dirty summary and document diff from the session.</summary>
    internal void RefreshFromSession()
    {
        var session = _shell.Session;
        if (session is null)
        {
            WorkspaceTitle = "No project open";
            DirtySummary = "No project open";
            DiffSummary = "No project open";
            IsDirty = false;
            _workspaceDiagnostics = [];
            Diagnostics.Clear();
            DiffChanges.Clear();
            _shell.RaiseCommandStates();
            return;
        }

        IsDirty = session.HasChanges;
        DirtySummary = session.HasChanges
            ? FormattableString.Invariant($"{session.DirtyDocuments.Count} dirty document(s)")
            : "Clean";

        var diff = session.Diff();
        DiffChanges.Clear();
        foreach (var change in diff.Changes)
        {
            DiffChanges.Add(
                new DiffItemViewModel(
                    change.Path,
                    change.Kind.ToString(),
                    ShortHash(change.Before),
                    ShortHash(change.After)
                )
            );
        }

        DiffSummary = diff.HasChanges
            ? FormattableString.Invariant($"{diff.Changes.Length} document(s) changed")
            : "No document changes";
        _shell.RaiseCommandStates();
    }

    internal void ApplyDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        _workspaceDiagnostics = [.. diagnostics];
        RefreshDiagnostics();
    }

    internal async Task ValidateAfterEditAsync()
    {
        try
        {
            await ValidateCoreAsync(_options.ValidationDebounce, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            _shell.StatusMessage = FormattableString.Invariant($"Validation failed: {exception.Message}");
        }
    }

    internal void RaiseStates()
    {
        ValidateCommand.RaiseCanExecuteChanged();
        NavigateDiagnosticCommand.RaiseCanExecuteChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shell.MapModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _shell.DefinitionModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _shell.DefinitionModule.EditStaged -= OnModuleEditStaged;
        _shell.TilesetModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _shell.TilesetModule.EditStaged -= OnModuleEditStaged;
        _shell.AnimationsModule.EditStaged -= OnModuleEditStaged;
        _shell.LocalizationModule.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
        _shell.LocalizationModule.EditStaged -= OnModuleEditStaged;
        _validation.Dispose();
    }

    private async Task ValidateCoreAsync(TimeSpan debounce, CancellationToken ct)
    {
        var session = _shell.Session;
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
            var result = await _validation.ValidateAsync(session.ValidateAsync, debounce, ct).ConfigureAwait(true);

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

    private void ApplyValidationResult(IProjectSession session, WorkspaceValidationResult result)
    {
        if (!ReferenceEquals(_shell.Session, session))
        {
            return;
        }

        ApplyDiagnostics(result.Diagnostics);
    }

    private void OnModuleDiagnosticsChanged(object? sender, EventArgs e) => RefreshDiagnostics();

    private void OnModuleEditStaged(object? sender, EventArgs e) => _ = ValidateAfterEditAsync();

    private void RefreshDiagnostics()
    {
        var combined = _workspaceDiagnostics
            .AddRange(_shell.MapModule.EditorDiagnostics)
            .AddRange(_shell.DefinitionModule.EditorDiagnostics)
            .AddRange(_shell.TilesetModule.EditorDiagnostics)
            .AddRange(_shell.LocalizationModule.EditorDiagnostics);
        ShowDiagnostics(combined);
        ErrorCount = combined.Count(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        WarningCount = combined.Count(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning);
        ValidationSummary =
            ErrorCount > 0 ? FormattableString.Invariant($"{ErrorCount} error(s) · {WarningCount} warning(s)")
            : WarningCount > 0 ? FormattableString.Invariant($"Valid · {WarningCount} warning(s)")
            : "Valid";
    }

    private void ShowDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        Diagnostics.Clear();
        foreach (var diagnostic in diagnostics)
        {
            var session = _shell.Session;
            // The session does not know the localization editor's own sources, so ask that editor first.
            DocumentPath? target =
                _shell.LocalizationModule.TryResolveDiagnostic(diagnostic, out var localizationPath) ? localizationPath
                : session is not null && session.TryResolveDiagnostic(diagnostic, out var sessionPath) ? sessionPath
                : null;
            Diagnostics.Add(new DiagnosticItemViewModel(diagnostic, target, NavigateToDiagnostic));
        }
    }

    private void NavigateToDiagnostic(DiagnosticItemViewModel item)
    {
        if (item.Target is not { } path)
        {
            _shell.StatusMessage = "This diagnostic has no editable source.";
            return;
        }

        var moduleId = ModuleFor(path);
        var module = _shell.Modules.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, moduleId, StringComparison.Ordinal)
        );
        if (module is not null)
        {
            _shell.SelectedModule = module;
        }

        switch (path.Kind)
        {
            case DocumentKind.Definition when path.Type == ContentType.Of<TilesetDefinition>():
                _shell.TilesetModule.Select(path);
                break;
            case DocumentKind.Definition:
                _shell.DefinitionModule.Select(path);
                break;
            case DocumentKind.Localization:
                _shell.LocalizationModule.Select(path);
                break;
        }

        NavigationTarget = path.ToString();
        _shell.StatusMessage = FormattableString.Invariant($"Navigate to {path}.");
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

    private static string? ShortHash(ContentHash? hash) => hash is { } value ? value.ToHex()[..8] : null;
}
