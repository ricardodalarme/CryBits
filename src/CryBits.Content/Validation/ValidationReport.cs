using CryBits.Core.Diagnostics;
using System.Collections.ObjectModel;

namespace CryBits.Content.Validation;

/// <summary>
/// The outcome of one <see cref="ContentValidator"/> pass.
/// </summary>
/// <remarks>
/// <para>
/// A report holds every diagnostic the validator produced, already ordered by severity (errors
/// first), then by <see cref="Diagnostic.Code"/> ordinal, then by <see cref="Diagnostic.Source"/>
/// ordinal. Two validation passes over the same snapshot therefore return the same sequence, which
/// keeps editor output and test expectations stable.
/// </para>
/// <para>
/// The report is immutable. It never references the snapshot it was produced from and can be kept,
/// shared, or logged after the snapshot is released.
/// </para>
/// </remarks>
public sealed class ValidationReport
{
    private readonly ReadOnlyCollection<Diagnostic> _diagnostics;

    /// <summary>Creates a report from a validation bag and sorts its diagnostics canonically.</summary>
    /// <param name="bag">The bag filled by one validation pass.</param>
    /// <exception cref="ArgumentNullException"><paramref name="bag"/> is <see langword="null"/>.</exception>
    internal ValidationReport(DiagnosticBag bag)
    {
        ArgumentNullException.ThrowIfNull(bag);

        var ordered = new Diagnostic[bag.Count];
        var index = 0;
        foreach (var diagnostic in bag.Items)
        {
            ordered[index++] = diagnostic;
        }

        Array.Sort(ordered, Compare);

        var errorCount = 0;
        var warningCount = 0;
        foreach (var diagnostic in ordered)
        {
            switch (diagnostic.Severity)
            {
                case DiagnosticSeverity.Error:
                    errorCount++;
                    break;
                case DiagnosticSeverity.Warning:
                    warningCount++;
                    break;
                default:
                    break;
            }
        }

        _diagnostics = Array.AsReadOnly(ordered);
        ErrorCount = errorCount;
        WarningCount = warningCount;
    }

    /// <summary>The diagnostics in canonical order.</summary>
    /// <remarks>Errors come first, then warnings, then informational entries.</remarks>
    public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    /// <summary>Returns <see langword="true"/> when the report contains at least one error.</summary>
    public bool HasErrors => ErrorCount > 0;

    /// <summary>The number of <see cref="DiagnosticSeverity.Error"/> diagnostics.</summary>
    public int ErrorCount { get; }

    /// <summary>The number of <see cref="DiagnosticSeverity.Warning"/> diagnostics.</summary>
    public int WarningCount { get; }

    /// <summary>Returns <see langword="true"/> when the content has no blocking error.</summary>
    /// <remarks>A valid report may still carry warnings; check <see cref="WarningCount"/> for those.</remarks>
    public bool IsValid => !HasErrors;

    /// <summary>Orders two diagnostics by severity, code, source, and message.</summary>
    private static int Compare(Diagnostic left, Diagnostic right)
    {
        var result = ((int)right.Severity).CompareTo((int)left.Severity);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Code, right.Code);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(left.Source, right.Source);
        return result != 0 ? result : string.CompareOrdinal(left.Message, right.Message);
    }
}
