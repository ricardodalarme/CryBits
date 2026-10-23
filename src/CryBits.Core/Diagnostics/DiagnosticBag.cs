using System.Collections.ObjectModel;

namespace CryBits.Core.Diagnostics;

/// <summary>
/// An ordered collection of <see cref="Diagnostic"/> values with severity counts.
/// </summary>
/// <remarks>
/// <para>
/// Validation collects every problem it finds instead of stopping at the first one, then reports the
/// whole bag. The bag preserves insertion order so editor output is stable.
/// </para>
/// <para>
/// The bag is a mutable builder owned by one validation pass. It is not thread-safe and is not part of
/// authoritative simulation state.
/// </para>
/// </remarks>
public sealed class DiagnosticBag
{
    private readonly List<Diagnostic> _items = [];
    private ReadOnlyCollection<Diagnostic>? _itemsView;
    private int _errorCount;
    private int _warningCount;

    /// <summary>The diagnostics in insertion order.</summary>
    /// <remarks>
    /// The value is a live read-only view: it reflects later <see cref="Add"/> and
    /// <see cref="Clear"/> calls, and it cannot be cast back to a mutable list to bypass the counts.
    /// </remarks>
    public IReadOnlyList<Diagnostic> Items => _itemsView ??= _items.AsReadOnly();

    /// <summary>The total number of diagnostics.</summary>
    public int Count => _items.Count;

    /// <summary>The number of <see cref="DiagnosticSeverity.Error"/> diagnostics.</summary>
    public int ErrorCount => _errorCount;

    /// <summary>The number of <see cref="DiagnosticSeverity.Warning"/> diagnostics.</summary>
    public int WarningCount => _warningCount;

    /// <summary>Returns <see langword="true"/> when the bag contains at least one error.</summary>
    public bool HasErrors => _errorCount > 0;

    /// <summary>Adds one diagnostic.</summary>
    /// <param name="diagnostic">The diagnostic to add.</param>
    public void Add(Diagnostic diagnostic)
    {
        _items.Add(diagnostic);

        switch (diagnostic.Severity)
        {
            case DiagnosticSeverity.Error:
                _errorCount++;
                break;
            case DiagnosticSeverity.Warning:
                _warningCount++;
                break;
            default:
                break;
        }
    }

    /// <summary>Adds every diagnostic from a sequence, preserving order.</summary>
    /// <param name="diagnostics">The diagnostics to add. Must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostics"/> is <see langword="null"/>.</exception>
    public void AddRange(IEnumerable<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        foreach (var diagnostic in diagnostics)
        {
            Add(diagnostic);
        }
    }

    /// <summary>Removes every diagnostic and resets the counts.</summary>
    public void Clear()
    {
        _items.Clear();
        _errorCount = 0;
        _warningCount = 0;
    }
}
