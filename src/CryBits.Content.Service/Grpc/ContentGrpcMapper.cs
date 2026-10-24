using System.Globalization;
using CryBits.Content.Service.Content;
using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Service.Contracts;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using ProtoReport = CryBits.Content.Service.Contracts.ValidationReport;
using PersistedStatus = CryBits.Content.Service.Persistence.RevisionStatus;

namespace CryBits.Content.Service.Grpc;

/// <summary>Maps domain results to generated protocol messages.</summary>
internal static class ContentGrpcMapper
{
    internal static ProtoReport ToProto(ValidationReportDocument document, ContentHash reportHash)
    {
        ArgumentNullException.ThrowIfNull(document);

        var message = new ProtoReport
        {
            HasErrors = document.HasErrors,
            ReportHash = reportHash == ContentHash.Empty ? string.Empty : reportHash.ToHex(),
        };

        foreach (var diagnostic in document.Diagnostics)
        {
            message.Diagnostics.Add(new DiagnosticMessage
            {
                Code = diagnostic.Code,
                Severity = diagnostic.Severity,
                Message = diagnostic.Message,
                Source = diagnostic.Source ?? string.Empty,
            });
        }

        return message;
    }

    internal static RevisionMessage ToProto(PublishedRevision revision) =>
        new()
        {
            Revision = revision.Revision.Value.ToString("D"),
            ParentRevision = revision.ParentRevision.IsEmpty ? string.Empty : revision.ParentRevision.Value.ToString("D"),
            Status = ToProto(revision.Status),
            BundleHash = revision.BundleHash == ContentHash.Empty ? string.Empty : revision.BundleHash.ToHex(),
            SchemaHash = revision.SchemaHash == ContentHash.Empty ? string.Empty : revision.SchemaHash.ToHex(),
            ValidationReportHash = revision.ReportHash == ContentHash.Empty ? string.Empty : revision.ReportHash.ToHex(),
            CreatedAt = revision.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            CreatedBy = revision.CreatedBy,
            Live = revision.Status == PersistedStatus.Live,
            Report = ToProto(revision.Report, revision.ReportHash),
        };

    internal static RevisionStatus ToProto(PersistedStatus status) =>
        status switch
        {
            PersistedStatus.Validated => RevisionStatus.Validated,
            PersistedStatus.Live => RevisionStatus.Live,
            PersistedStatus.Archived => RevisionStatus.Archived,
            PersistedStatus.Failed => RevisionStatus.Failed,
            _ => RevisionStatus.Unspecified,
        };

    internal static string ToProto(ChangeKind kind) =>
        kind switch
        {
            ChangeKind.Added => "added",
            ChangeKind.Removed => "removed",
            _ => "modified",
        };

    internal static bool TryParseRevision(string value, out ContentRevision revision, out string error)
    {
        revision = ContentRevision.Empty;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (Guid.TryParse(value, out var guid) && guid != Guid.Empty)
        {
            revision = new ContentRevision(guid);
            return true;
        }

        error = FormattableString.Invariant($"'{value}' is not a content revision UUID.");
        return false;
    }
}
