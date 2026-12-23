using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Workspace.Validation;

/// <summary>
/// The stable diagnostic codes owned by the workspace rather than by <c>ContentValidator</c>.
/// </summary>
/// <remarks>
/// Codes follow the same <c>content.&lt;area&gt;.&lt;rule&gt;</c> shape as
/// <see cref="CryBits.Content.Validation.ValidationCodes"/> and are part of the editor/tooling contract.
/// </remarks>
public static class WorkspaceValidationCodes
{
    /// <summary>A draft holds content but has no revision to materialize it under.</summary>
    public const string RevisionRequired = "content.workspace.revision-required";
}

/// <summary>
/// The outcome of one workspace validation pass.
/// </summary>
/// <remarks>
/// The result is either the ordinary <see cref="ValidationReport"/> or a workspace-level report that
/// carries <see cref="WorkspaceValidationCodes.RevisionRequired"/> when the draft has changes but no
/// revision to materialize them under. Validation is never allowed to throw for invalid or
/// unmaterializable content; it returns diagnostics instead.
/// </remarks>
public sealed record WorkspaceValidationResult
{
    private WorkspaceValidationResult(ValidationReport? report, ImmutableArray<Diagnostic> diagnostics)
    {
        Report = report;
        Diagnostics = diagnostics;
    }

    /// <summary>The validator report, or <see langword="null"/> when the draft could not be materialized.</summary>
    public ValidationReport? Report { get; }

    /// <summary>The diagnostics in canonical order.</summary>
    public ImmutableArray<Diagnostic> Diagnostics { get; }

    /// <summary>Returns <see langword="true"/> when the draft has no revision to materialize under.</summary>
    public bool RevisionRequired => Diagnostics.Any(static diagnostic =>
        string.Equals(diagnostic.Code, WorkspaceValidationCodes.RevisionRequired, StringComparison.Ordinal));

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

    /// <summary>Creates the revision-required result.</summary>
    /// <returns>A result with one blocking workspace diagnostic.</returns>
    internal static WorkspaceValidationResult MissingRevision() =>
        new(
            null,
            [
                new Diagnostic(
                    WorkspaceValidationCodes.RevisionRequired,
                    DiagnosticSeverity.Error,
                    "The workspace has changes but no revision to materialize them under. Assign a draft revision or validate with a candidate revision.",
                    "workspace/revision"),
            ]);
}
