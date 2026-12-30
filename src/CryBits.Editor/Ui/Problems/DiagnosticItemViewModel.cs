using System.Windows.Input;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;

namespace CryBits.Editor.Ui.Problems;

/// <summary>
/// One validation diagnostic shown by the shell.
/// </summary>
/// <remarks>
/// The item resolves its own source document once, at construction, so navigating never re-runs the
/// workspace resolver from a template and the panel can show the exact document path ahead of time.
/// </remarks>
public sealed class DiagnosticItemViewModel
{
    private readonly Action<DiagnosticItemViewModel>? _navigate;

    /// <summary>Creates a diagnostic item.</summary>
    /// <param name="diagnostic">The diagnostic.</param>
    /// <param name="target">The editable document the source resolves to, or <see langword="null"/>.</param>
    /// <param name="navigate">The navigation callback, or <see langword="null"/>.</param>
    /// <param name="location">Where the problem is, as the author reads it.</param>
    /// <param name="message">The problem as the author reads it, when it differs from the diagnostic's own.</param>
    public DiagnosticItemViewModel(
        Diagnostic diagnostic,
        DocumentPath? target = null,
        Action<DiagnosticItemViewModel>? navigate = null,
        string? location = null,
        string? message = null
    )
    {
        Message = message ?? diagnostic.Message;
        Location = location ?? target?.ToString() ?? diagnostic.Source ?? string.Empty;
        Diagnostic = diagnostic;
        Target = target;
        _navigate = navigate;
        NavigateCommand = new RelayCommand(() => _navigate?.Invoke(this), () => CanNavigate);
    }

    /// <summary>The underlying diagnostic.</summary>
    public Diagnostic Diagnostic { get; }

    /// <summary>The resolved document, or <see langword="null"/> when the source is not addressable.</summary>
    public DocumentPath? Target { get; }

    /// <summary>The stable diagnostic code.</summary>
    public string Code => Diagnostic.Code;

    /// <summary>The severity label.</summary>
    public string Severity => Diagnostic.Severity.ToString();

    /// <summary>The human-readable message.</summary>
    public string Message { get; }

    /// <summary>Where the problem is, such as <c>Maps › Old Mine</c>.</summary>
    public string Location { get; }

    /// <summary>Whether the problem blocks Play.</summary>
    public bool IsError => Diagnostic.Severity == DiagnosticSeverity.Error;

    /// <summary>Whether the diagnostic can navigate to an editable document.</summary>
    public bool CanNavigate => Target is not null;

    /// <inheritdoc />
    public override string ToString() => Message;

    /// <summary>Navigates to the source document.</summary>
    public ICommand NavigateCommand { get; }
}
