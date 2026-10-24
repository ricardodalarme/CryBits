using CryBits.Content.Service.Content;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Hosting;
using CryBits.Core.Ids;
using Grpc.Core;
using ValidationRpc = CryBits.Content.Service.Contracts.Validation;

namespace CryBits.Content.Service.Grpc;

/// <summary>Implements explicit draft and revision validation queries.</summary>
/// <remarks>
/// Validation is read-only: it never promotes, stores a bundle, or changes the live revision.
/// </remarks>
public sealed class ValidationGrpcService : ValidationRpc.ValidationBase
{
    private readonly ContentWorkspaceService _workspaces;
    private readonly ContentPublishService _publish;

    /// <summary>Creates the validation service.</summary>
    /// <param name="workspaces">The workspace service.</param>
    /// <param name="publish">The revision service.</param>
    public ValidationGrpcService(ContentWorkspaceService workspaces, ContentPublishService publish)
    {
        ArgumentNullException.ThrowIfNull(workspaces);
        ArgumentNullException.ThrowIfNull(publish);
        _workspaces = workspaces;
        _publish = publish;
    }

    /// <inheritdoc />
    public override async Task<ValidationReportReply> ValidateDraft(
        ValidateDraftRequest request,
        ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Validating a draft requires the content editor role.");
        if (!Guid.TryParse(request.WorkspaceId, out var workspaceId) || workspaceId == Guid.Empty)
        {
            throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.InvalidArgument,
                FormattableString.Invariant($"'{request.WorkspaceId}' is not a workspace identity."));
        }

        var state = await _workspaces.LoadAsync(workspaceId, context.CancellationToken).ConfigureAwait(false);
        if (state.IsFailure)
        {
            throw ContentGrpcErrors.From(state.Error);
        }

        var validation = state.Value.Workspace.Validate(state.Value.DraftRevision, context.CancellationToken);
        var report = ContentReportSerializer.Serialize(validation.Diagnostics, validation.HasErrors);
        return new ValidationReportReply
        {
            Report = ContentGrpcMapper.ToProto(
                ContentReportSerializer.ToDocument(validation.Diagnostics, validation.HasErrors),
                report.Hash),
        };
    }

    /// <inheritdoc />
    public override async Task<ValidationReportReply> GetReport(
        GetReportRequest request,
        ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Reading a report requires the content editor role.");
        if (!ContentGrpcMapper.TryParseRevision(request.Revision, out var revision, out var error) || revision.IsEmpty)
        {
            throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.InvalidArgument,
                string.IsNullOrEmpty(error) ? "A revision is required." : error);
        }

        var result = await _publish.GetAsync(revision, context.CancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? new ValidationReportReply
            {
                Report = ContentGrpcMapper.ToProto(result.Value.Report, result.Value.ReportHash),
            }
            : throw ContentGrpcErrors.From(result.Error);
    }
}
