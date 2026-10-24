using System.Collections.Immutable;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Workspace.Serialization;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Results;

namespace CryBits.Content.Service.Content;

/// <summary>A persisted validation report.</summary>
/// <param name="HasErrors">Whether at least one diagnostic is an error.</param>
/// <param name="Diagnostics">The diagnostics in canonical order.</param>
public sealed record ValidationReportDocument(
    bool HasErrors,
    ImmutableArray<DiagnosticDocument> Diagnostics);

/// <summary>One persisted diagnostic.</summary>
/// <param name="Code">The stable diagnostic code.</param>
/// <param name="Severity">The severity name.</param>
/// <param name="Message">The human-readable message.</param>
/// <param name="Source">The optional source.</param>
public sealed record DiagnosticDocument(
    string Code,
    string Severity,
    string Message,
    string? Source);

/// <summary>
/// Serializes validation reports into the durable form the content database stores.
/// </summary>
/// <remarks>
/// The report hash covers the canonical JSON, so a revision row can identify exactly the report that
/// justified a publish without storing a second copy of the snapshot. Severity is persisted as a
/// stable name rather than an ordinal so a future enum renumbering cannot reinterpret history.
/// </remarks>
public static class ContentReportSerializer
{
    /// <summary>Serializes a report.</summary>
    /// <param name="diagnostics">The diagnostics to persist.</param>
    /// <param name="hasErrors">Whether the report blocks publication.</param>
    /// <returns>The canonical JSON and its content hash.</returns>
    public static (string Json, ContentHash Hash) Serialize(
        IEnumerable<Diagnostic> diagnostics,
        bool hasErrors)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        var document = ToDocument(diagnostics, hasErrors);
        var json = ContentJson.Serialize(document);
        return (json, ContentHash.FromUtf8(json));
    }

    /// <summary>Converts diagnostics into their persisted document form.</summary>
    /// <param name="diagnostics">The diagnostics to convert.</param>
    /// <param name="hasErrors">Whether the report blocks publication.</param>
    /// <returns>The report document, canonically ordered.</returns>
    public static ValidationReportDocument ToDocument(
        IEnumerable<Diagnostic> diagnostics,
        bool hasErrors)
    {
        var ordered = diagnostics
            .OrderByDescending(static diagnostic => diagnostic.Severity)
            .ThenBy(static diagnostic => diagnostic.Code, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Source, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Message, StringComparer.Ordinal)
            .Select(static diagnostic => new DiagnosticDocument(
                diagnostic.Code,
                SeverityName(diagnostic.Severity),
                diagnostic.Message,
                diagnostic.Source))
            .ToImmutableArray();

        return new ValidationReportDocument(hasErrors, ordered);
    }

    /// <summary>Reads a persisted report.</summary>
    /// <param name="json">The JSON produced by <see cref="Serialize"/>.</param>
    /// <returns>The report, or a stable failure.</returns>
    public static Result<ValidationReportDocument> Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Result<ValidationReportDocument>.Fail(
                new Error(ContentServiceErrorCodes.NotFound, "The revision has no validation report."));
        }

        try
        {
            return Result<ValidationReportDocument>.Ok(
                ContentJson.Deserialize<ValidationReportDocument>(json));
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or ArgumentException)
        {
            return Result<ValidationReportDocument>.Fail(
                new Error(ContentServiceErrorCodes.Unavailable, "The stored validation report cannot be read."));
        }
    }

    /// <summary>Maps a severity to its stable persisted name.</summary>
    /// <param name="severity">The severity.</param>
    /// <returns>The name.</returns>
    public static string SeverityName(DiagnosticSeverity severity) =>
        severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            _ => "info",
        };
}
