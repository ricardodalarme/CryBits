using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Ui.Problems;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Panels.Shell;

/// <summary>Checking the open project: validation, diagnostics, navigation and dirty state.</summary>
public sealed partial class ShellValidation : ViewModelBase, IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly EditorShellOptions _options;
    private readonly EditorValidationCoordinator _validation = new();
    private readonly Dictionary<string, string> _names = [];
    private ImmutableArray<Diagnostic> _workspaceDiagnostics = [];
    private int _validationInFlight;
    private int _validationGeneration;
    private bool _disposed;

    internal ShellValidation(ShellViewModel shell, EditorShellOptions options)
    {
        _shell = shell;
        _options = options;
        foreach (var module in shell.Modules)
        {
            module.DiagnosticsChanged += OnModuleDiagnosticsChanged;
            module.EditStaged += OnModuleEditStaged;
        }

        ValidateCommand = new AsyncRelayCommand(
            () => ValidateAsync(),
            () => shell.Session is not null && !shell.IsBusy,
            shell.Fault("Validate")
        );
    }

    /// <summary>The validation diagnostics of the current draft.</summary>
    public ObservableCollection<DiagnosticItemViewModel> Diagnostics { get; } = [];

    /// <summary>Raised after <see cref="Diagnostics"/> were replaced.</summary>
    public event EventHandler? Published;

    /// <summary>When the draft was last checked, or <see langword="null"/>.</summary>
    public DateTime? CheckedAt
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The background validation command.</summary>
    public AsyncRelayCommand ValidateCommand { get; }

    /// <summary>The workspace title line.</summary>
    public string WorkspaceTitle
    {
        get;
        private set => SetProperty(ref field, value);
    } = "No project open";

    /// <summary>How many files differ from the last save.</summary>
    public int UnsavedCount
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The project's folder name, or a hint that none is open.</summary>
    public string ProjectName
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
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ErrorLabel));
            }
        }
    }

    /// <summary>The error count in words, as the status bar says it.</summary>
    public string ErrorLabel => ErrorCount == 1 ? "1 error" : FormattableString.Invariant($"{ErrorCount} errors");

    /// <summary>The number of warning diagnostics.</summary>
    public int WarningCount
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(WarningLabel));
            }
        }
    }

    /// <summary>The warning count in words, as the status bar says it.</summary>
    public string WarningLabel =>
        WarningCount == 1 ? "1 warning" : FormattableString.Invariant($"{WarningCount} warnings");

    /// <summary>Whether a validation pass is running.</summary>
    public bool IsValidating
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The selected diagnostic.</summary>
    public DiagnosticItemViewModel? SelectedDiagnostic
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Sets the title shown for the open project.</summary>
    /// <param name="title">The title line.</param>
    internal void SetWorkspaceTitle(string title)
    {
        WorkspaceTitle = title;
        ProjectName = Path.GetFileName(Path.TrimEndingDirectorySeparator(title));
    }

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
            IsDirty = false;
            UnsavedCount = 0;
            ProjectName = "No project open";
            _workspaceDiagnostics = [];
            Diagnostics.Clear();
            CheckedAt = null;
            Published?.Invoke(this, EventArgs.Empty);
            _shell.RaiseCommandStates();
            return;
        }

        IsDirty = session.HasChanges;
        UnsavedCount = session.DirtyDocuments.Count;
        DirtySummary = session.HasChanges
            ? FormattableString.Invariant($"{session.DirtyDocuments.Count} dirty document(s)")
            : "Clean";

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
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var module in _shell.Modules)
        {
            module.DiagnosticsChanged -= OnModuleDiagnosticsChanged;
            module.EditStaged -= OnModuleEditStaged;
        }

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

        CheckedAt = DateTime.Now;
        ApplyDiagnostics(result.Diagnostics);
    }

    private void OnModuleDiagnosticsChanged(object? sender, EventArgs e) => RefreshDiagnostics();

    private void OnModuleEditStaged(object? sender, EventArgs e) => _ = ValidateAfterEditAsync();

    private void RefreshDiagnostics()
    {
        var combined = _workspaceDiagnostics.AddRange(
            _shell.Modules.SelectMany(static module => module.EditorDiagnostics)
        );
        ShowDiagnostics(combined);
        ErrorCount = combined.Count(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        WarningCount = combined.Count(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning);
        ValidationSummary =
            ErrorCount > 0 ? FormattableString.Invariant($"{ErrorCount} error(s) · {WarningCount} warning(s)")
            : WarningCount > 0 ? FormattableString.Invariant($"Valid · {WarningCount} warning(s)")
            : "Valid";
        Published?.Invoke(this, EventArgs.Empty);
    }

    // Validation names things by identity. The names are kept after a removal, which is when they matter most.
    private void RememberNames()
    {
        if (_shell.Session is not { } session || !session.TryGetDraftSnapshot(out var draft))
        {
            return;
        }

        foreach (var catalog in draft.Definitions.Catalogs)
        {
            var kind = ContentType.Of(catalog.DefinitionType);
            foreach (var definition in catalog.Definitions)
            {
                var name = DefinitionForm.ReadName(definition);
                if (!name.IsEmpty)
                {
                    var id = kind.IdOf(definition);
                    _names[id.ToString("D")] = DefinitionLabel.For(id, name, draft.Localization);
                }
            }
        }
    }

    private string Readable(string message) =>
        FieldPath()
            .Replace(
                Identity().Replace(message, match => _names.GetValueOrDefault(match.Value, match.Value)),
                static match => string.Join(" > ", match.Groups["path"].Value.Split('.').Select(Part))
            );

    // "conditions[0]" reads as "conditions 1", and "buyConditions" as "buy conditions".
    private static string Part(string part)
    {
        var bracket = part.IndexOf('[', StringComparison.Ordinal);
        var name = Capital()
            .Replace(bracket < 0 ? part : part[..bracket], static m => " " + m.Value.ToLowerInvariant());
        return bracket < 0
            ? name
            : FormattableString.Invariant(
                $"{name} {int.Parse(part.AsSpan(bracket + 1, part.Length - bracket - 2), CultureInfo.InvariantCulture) + 1}"
            );
    }

    [GeneratedRegex(@"'(?<path>(\w+\[\d+\]\.?|\w+\.)+(\w+(\[\d+\])?)?)'")]
    private static partial Regex FieldPath();

    [GeneratedRegex("[A-Z]")]
    private static partial Regex Capital();

    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")]
    private static partial Regex Identity();

    private void ShowDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        RememberNames();
        Diagnostics.Clear();
        foreach (var diagnostic in diagnostics)
        {
            var target = TargetOf(diagnostic);
            var location = target is { } path ? _shell.Navigator.Describe(path) : null;
            Diagnostics.Add(
                new DiagnosticItemViewModel(diagnostic, target, Navigate, location, Readable(diagnostic.Message))
            );
        }

        DocumentPath[] errors =
        [
            .. Diagnostics
                .Where(static item => item.IsError && item.Target is not null)
                .Select(static item => item.Target!.Value),
        ];
        foreach (var module in _shell.Modules)
        {
            module.ShowErrors(errors);
        }
    }

    // A module knows the sources of its own editor, which the session does not, so it answers first.
    private DocumentPath? TargetOf(Diagnostic diagnostic)
    {
        foreach (var module in _shell.Modules)
        {
            if (module.TryResolveDiagnostic(diagnostic, out var found))
            {
                return found;
            }
        }

        return _shell.Session is { } session && session.TryResolveDiagnostic(diagnostic, out var path) ? path : null;
    }

    /// <summary>Opens the source of a problem, or says that it has none.</summary>
    public void Navigate(DiagnosticItemViewModel item)
    {
        if (item.Target is not { } path || !_shell.Navigator.Reveal(path))
        {
            _shell.StatusMessage = "This diagnostic has no editable source.";
            return;
        }

        _shell.StatusMessage = FormattableString.Invariant($"Opened {item.Location}.");
    }

    /// <summary>A changed document as a dialog lists it.</summary>
    internal DialogRow RowFor(DocumentPath path)
    {
        var module = _shell.Modules.FirstOrDefault(candidate => candidate.Handles(path));
        var kind = path.Type?.Title ?? path.Kind.ToString();
        return new DialogRow(module?.NameOf(path) ?? module?.Title ?? path.ToString(), kind.ToLowerInvariant());
    }
}
