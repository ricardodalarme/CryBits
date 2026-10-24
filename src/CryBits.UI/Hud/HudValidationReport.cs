using CryBits.Core.Diagnostics;
using System.Collections.Immutable;

namespace CryBits.UI.Hud;

/// <summary>
/// The deterministic outcome of one HUD validation pass.
/// </summary>
/// <remarks>
/// Diagnostics are ordered by severity (errors first), then code, then source, then message, so two
/// passes over the same document and context produce the same sequence. The report is immutable and
/// never references the document it came from.
/// </remarks>
public sealed class HudValidationReport
{
    /// <summary>A report with no diagnostics.</summary>
    public static readonly HudValidationReport Empty = new([]);

    private HudValidationReport(ImmutableArray<Diagnostic> diagnostics)
    {
        Diagnostics = diagnostics;

        var errors = 0;
        var warnings = 0;
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity == DiagnosticSeverity.Error)
            {
                errors++;
            }
            else if (diagnostic.Severity == DiagnosticSeverity.Warning)
            {
                warnings++;
            }
        }

        ErrorCount = errors;
        WarningCount = warnings;
    }

    /// <summary>The diagnostics in canonical order.</summary>
    public ImmutableArray<Diagnostic> Diagnostics { get; }

    /// <summary>The number of blocking errors.</summary>
    public int ErrorCount { get; }

    /// <summary>The number of warnings.</summary>
    public int WarningCount { get; }

    /// <summary>Returns <see langword="true"/> when at least one diagnostic blocks the document.</summary>
    public bool HasErrors => ErrorCount > 0;

    /// <summary>Returns <see langword="true"/> when no diagnostic blocks the document.</summary>
    public bool IsValid => ErrorCount == 0;

    /// <summary>Creates a report from an unsorted diagnostic sequence.</summary>
    /// <param name="diagnostics">The diagnostics produced by one validation pass.</param>
    /// <returns>The canonical report.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostics"/> is <see langword="null"/>.</exception>
    internal static HudValidationReport Create(IEnumerable<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        var sorted = diagnostics.ToArray();
        Array.Sort(sorted, static (left, right) =>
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
        });

        return new HudValidationReport([.. sorted]);
    }
}

/// <summary>
/// Thrown when a HUD document is structurally invalid and cannot be resolved or laid out.
/// </summary>
/// <remarks>
/// This is a startup/programmer error: a shipped document is validated at build time and a content
/// publish cannot activate an invalid one. The exception carries the full report so the host can log
/// every problem instead of only the first.
/// </remarks>
public sealed class HudValidationException : Exception
{
    /// <summary>Creates the exception from a report.</summary>
    /// <param name="documentId">The document identity that failed.</param>
    /// <param name="report">The validation report.</param>
    public HudValidationException(string documentId, HudValidationReport report)
        : base(FormattableString.Invariant(
            $"The HUD document '{documentId}' is invalid: {report.ErrorCount} error(s), {report.WarningCount} warning(s)."))
    {
        DocumentId = documentId;
        Report = report;
    }

    /// <summary>The document identity that failed validation.</summary>
    public string DocumentId { get; }

    /// <summary>The full validation report.</summary>
    public HudValidationReport Report { get; }
}

/// <summary>
/// Thrown when a binding names an element the document does not define.
/// </summary>
/// <remarks>
/// The rule is deliberate: a missing element is a startup error, not a silently absent control. A HUD
/// that renders a bar with no value because a document revision renamed an id is worse than a client that
/// refuses to start, because the player sees a plausible but wrong screen.
/// </remarks>
public sealed class HudElementMissingException : Exception
{
    /// <summary>Creates the exception for one missing element.</summary>
    /// <param name="elementId">The element id a binding required.</param>
    /// <param name="documentId">The document that was searched.</param>
    public HudElementMissingException(HudElementId elementId, string documentId)
        : base(FormattableString.Invariant(
            $"The HUD document '{documentId}' does not define the element '{elementId}'."))
    {
        ElementId = elementId;
        DocumentId = documentId;
    }

    /// <summary>The missing element id.</summary>
    public HudElementId ElementId { get; }

    /// <summary>The document identity that was searched.</summary>
    public string DocumentId { get; }
}
