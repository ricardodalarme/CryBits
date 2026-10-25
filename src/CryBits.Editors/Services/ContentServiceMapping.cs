using CryBits.Content.Service.Contracts;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Editors.Services;

/// <summary>
/// Maps <c>content.v1</c> messages to the editor's small revision and diagnostic types.
/// </summary>
/// <remarks>
/// The mapping is public only so the architecture and gateway tests can pin the stable status,
/// severity, and revision parsing without a live gRPC endpoint. View models never receive a service
/// contract type.
/// </remarks>
public static class ContentServiceMapping
{
    /// <summary>Maps one revision message.</summary>
    /// <param name="message">The service revision.</param>
    /// <returns>The editor revision record.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    public static EditorRevisionRecord ToRecord(RevisionMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return new EditorRevisionRecord(
            ParseRevision(message.Revision),
            ParseRevision(message.ParentRevision),
            message.Status.ToString(),
            message.ValidationReportHash,
            message.CreatedBy,
            message.CreatedAt,
            message.Live || message.Status == RevisionStatus.Live);
    }

    /// <summary>Parses a service revision string.</summary>
    /// <param name="value">The canonical revision text.</param>
    /// <returns>The revision, or <see cref="ContentRevision.Empty"/> when the text is not a GUID.</returns>
    public static ContentRevision ParseRevision(string? value) =>
        Guid.TryParse(value, out var id) ? new ContentRevision(id) : ContentRevision.Empty;

    /// <summary>Maps a service validation report to editor diagnostics.</summary>
    /// <param name="report">The service report.</param>
    /// <returns>The diagnostics in service order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is <see langword="null"/>.</exception>
    public static ImmutableArray<Diagnostic> ToDiagnostics(ValidationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var builder = ImmutableArray.CreateBuilder<Diagnostic>(report.Diagnostics.Count);
        foreach (var diagnostic in report.Diagnostics)
        {
            builder.Add(ToDiagnostic(diagnostic));
        }

        return builder.MoveToImmutable();
    }

    /// <summary>Maps one service diagnostic.</summary>
    /// <param name="message">The service diagnostic.</param>
    /// <returns>The editor diagnostic.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    public static Diagnostic ToDiagnostic(DiagnosticMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var severity = message.Severity switch
        {
            "error" => DiagnosticSeverity.Error,
            "warning" => DiagnosticSeverity.Warning,
            _ => DiagnosticSeverity.Info,
        };

        return new Diagnostic(
            message.Code,
            severity,
            message.Message,
            string.IsNullOrEmpty(message.Source) ? null : message.Source);
    }
}
