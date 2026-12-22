using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;
using System.Windows.Input;

namespace CryBits.Editors.ViewModels;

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
    public DiagnosticItemViewModel(
        Diagnostic diagnostic,
        DocumentPath? target = null,
        Action<DiagnosticItemViewModel>? navigate = null)
    {
        Diagnostic = diagnostic;
        Target = target;
        _navigate = navigate;
        NavigateCommand = new RelayCommand(
            () => _navigate?.Invoke(this),
            () => CanNavigate);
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
    public string Message => Diagnostic.Message;

    /// <summary>The source document path, or the raw source when it is not addressable.</summary>
    public string Location => Target is { } target ? target.ToString() : Diagnostic.Source ?? string.Empty;

    /// <summary>Whether the diagnostic can navigate to an editable document.</summary>
    public bool CanNavigate => Target is not null;

    /// <summary>Navigates to the source document.</summary>
    public ICommand NavigateCommand { get; }
}

/// <summary>
/// One document change shown by the publish diff.
/// </summary>
public sealed class DiffItemViewModel
{
    /// <summary>Creates a diff item.</summary>
    /// <param name="path">The changed document.</param>
    /// <param name="kind">The change kind text.</param>
    /// <param name="before">The base document hash, or <see langword="null"/>.</param>
    /// <param name="after">The draft document hash, or <see langword="null"/>.</param>
    public DiffItemViewModel(
        DocumentPath path,
        string kind,
        string? before,
        string? after)
    {
        Path = path.ToString();
        Kind = kind;
        Before = before ?? "—";
        After = after ?? "—";
    }

    /// <summary>The changed document path.</summary>
    public string Path { get; }

    /// <summary>The change kind, such as <c>Modified</c>.</summary>
    public string Kind { get; }

    /// <summary>The short base hash or a dash.</summary>
    public string Before { get; }

    /// <summary>The short draft hash or a dash.</summary>
    public string After { get; }
}
