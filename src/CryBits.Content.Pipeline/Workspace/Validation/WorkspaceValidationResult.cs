using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Workspace.Validation;

/// <summary>
/// The outcome of one workspace validation pass.
/// </summary>
/// <remarks>Validation returns diagnostics instead of throwing for invalid content.</remarks>
public sealed record WorkspaceValidationResult
{
    private WorkspaceValidationResult(ValidationReport report, ImmutableArray<Diagnostic> diagnostics)
    {
        Report = report;
        Diagnostics = diagnostics;
    }

    /// <summary>The validator report.</summary>
    public ValidationReport Report { get; }

    /// <summary>The diagnostics in canonical order.</summary>
    public ImmutableArray<Diagnostic> Diagnostics { get; }

    /// <summary>The number of blocking diagnostics.</summary>
    public int ErrorCount => Diagnostics.Count(static diagnostic =>
        diagnostic.Severity == DiagnosticSeverity.Error);

    /// <summary>The number of warning diagnostics.</summary>
    public int WarningCount => Diagnostics.Count(static diagnostic =>
        diagnostic.Severity == DiagnosticSeverity.Warning);

    /// <summary>Returns <see langword="true"/> when the draft has a blocking diagnostic.</summary>
    public bool HasErrors => ErrorCount > 0;

    /// <summary>Returns <see langword="true"/> when the draft has no blocking diagnostic.</summary>
    public bool IsValid => !HasErrors;

    /// <summary>Wraps an ordinary validation report.</summary>
    /// <param name="report">The report produced by <c>ContentValidator</c>.</param>
    /// <returns>A result whose diagnostics are the report's diagnostics.</returns>
    internal static WorkspaceValidationResult FromReport(ValidationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new WorkspaceValidationResult(report, ImmutableArray.CreateRange(report.Diagnostics));
    }

    /// <summary>Adds diagnostics from a check outside the snapshot, such as the interface folder.</summary>
    /// <param name="result">The snapshot validation result.</param>
    /// <param name="extra">The additional diagnostics.</param>
    /// <returns>The combined result.</returns>
    internal static WorkspaceValidationResult WithDiagnostics(
        WorkspaceValidationResult result,
        ImmutableArray<Diagnostic> extra) =>
        extra.IsEmpty ? result : new WorkspaceValidationResult(result.Report, result.Diagnostics.AddRange(extra));
}
