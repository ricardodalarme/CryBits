using System.Collections.Immutable;
using CryBits.Content.Service.Content;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Hosting;
using CryBits.Content.Workspace.Editing;
using CryBits.Content.Workspace.Serialization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using Grpc.Core;
using ProtoWorkspace = CryBits.Content.Service.Contracts.Workspace;

namespace CryBits.Content.Service.Grpc;

/// <summary>Implements the workspace draft protocol.</summary>
/// <remarks>
/// Every call requires the editor role. The handler never reconstructs a workspace by trusting the
/// client: it loads the persisted edit log and replays it against the immutable base bundle.
/// </remarks>
public sealed class WorkspacesGrpcService : Workspaces.WorkspacesBase
{
    private readonly ContentWorkspaceService _workspaces;

    /// <summary>Creates the workspace service.</summary>
    /// <param name="workspaces">The persisted workspace service.</param>
    public WorkspacesGrpcService(ContentWorkspaceService workspaces)
    {
        ArgumentNullException.ThrowIfNull(workspaces);
        _workspaces = workspaces;
    }

    /// <inheritdoc />
    public override async Task<ProtoWorkspace> Open(
        OpenWorkspaceRequest request,
        ServerCallContext context)
    {
        var principal = ContentCaller.Require(context, static caller => caller.CanEdit, "Opening a draft requires the content editor role.");
        if (!ContentGrpcMapper.TryParseRevision(request.BaseRevision, out var baseRevision, out var error))
        {
            throw ContentGrpcErrors.Create(ContentServiceErrorCodes.InvalidArgument, error);
        }

        var result = await _workspaces.OpenAsync(baseRevision, principal.Actor, context.CancellationToken)
            .ConfigureAwait(false);
        return ToProto(result);
    }

    /// <inheritdoc />
    public override async Task<ProtoWorkspace> Get(GetWorkspaceRequest request, ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Reading a draft requires the content editor role.");
        var state = await _workspaces.LoadAsync(ParseWorkspaceId(request.WorkspaceId), context.CancellationToken)
            .ConfigureAwait(false);
        return ToProto(state);
    }

    /// <inheritdoc />
    public override async Task<SaveDraftReply> SaveDraft(
        SaveDraftRequest request,
        ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Saving a draft requires the content editor role.");

        if (!ContentGrpcMapper.TryParseRevision(request.BaseRevision, out var baseRevision, out var revisionError) ||
            baseRevision.IsEmpty)
        {
            throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.InvalidArgument,
                string.IsNullOrEmpty(revisionError) ? "Saving a draft requires its base revision." : revisionError);
        }

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(request.Edits.Count);
        foreach (var message in request.Edits)
        {
            var edit = WorkspaceEditCodec.Deserialize(message.Kind, message.PayloadJson);
            if (edit.IsFailure)
            {
                throw ContentGrpcErrors.Create(ContentServiceErrorCodes.InvalidArgument, edit.Error.Message);
            }

            edits.Add(edit.Value);
        }

        var hashes = ImmutableArray.CreateBuilder<ContentHash>(request.AssetHashes.Count);
        foreach (var hash in request.AssetHashes)
        {
            try
            {
                hashes.Add(ContentHash.Parse(hash));
            }
            catch (FormatException)
            {
                throw ContentGrpcErrors.Create(
                    ContentServiceErrorCodes.InvalidArgument,
                    FormattableString.Invariant($"'{hash}' is not a SHA-256 content hash."));
            }
        }

        var result = await _workspaces.SaveDraftAsync(
            ParseWorkspaceId(request.WorkspaceId),
            baseRevision,
            edits.MoveToImmutable(),
            hashes.MoveToImmutable(),
            context.CancellationToken).ConfigureAwait(false);

        return new SaveDraftReply { Workspace = ToProto(result) };
    }

    /// <inheritdoc />
    public override async Task<WorkspaceDiffReply> Diff(WorkspaceRequest request, ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Diffing a draft requires the content editor role.");
        var state = await _workspaces.LoadAsync(ParseWorkspaceId(request.WorkspaceId), context.CancellationToken)
            .ConfigureAwait(false);
        if (state.IsFailure)
        {
            throw ContentGrpcErrors.From(state.Error);
        }

        var diff = state.Value.Workspace.Diff();
        var reply = new WorkspaceDiffReply { HasConflicts = diff.HasConflicts };
        foreach (var change in diff.Changes)
        {
            reply.Changes.Add(new DocumentChangeMessage
            {
                Path = change.Path.ToString(),
                Kind = ContentGrpcMapper.ToProto(change.Kind),
                BeforeHash = change.Before is { } before ? before.ToHex() : string.Empty,
                AfterHash = change.After is { } after ? after.ToHex() : string.Empty,
            });
        }

        return reply;
    }

    /// <inheritdoc />
    public override async Task<ValidateWorkspaceReply> Validate(WorkspaceRequest request, ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Validating a draft requires the content editor role.");
        var state = await _workspaces.LoadAsync(ParseWorkspaceId(request.WorkspaceId), context.CancellationToken)
            .ConfigureAwait(false);
        if (state.IsFailure)
        {
            throw ContentGrpcErrors.From(state.Error);
        }

        var validation = state.Value.Workspace.Validate(state.Value.DraftRevision, context.CancellationToken);
        var report = ContentReportSerializer.Serialize(validation.Diagnostics, validation.HasErrors);
        return new ValidateWorkspaceReply
        {
            Report = ContentGrpcMapper.ToProto(
                ContentReportSerializer.ToDocument(validation.Diagnostics, validation.HasErrors),
                report.Hash),
        };
    }

    private static ProtoWorkspace ToProto(CryBits.Core.Results.Result<WorkspaceState> result)
    {
        if (result.IsFailure)
        {
            throw ContentGrpcErrors.From(result.Error);
        }

        var state = result.Value;
        var message = new ProtoWorkspace
        {
            WorkspaceId = state.Id.ToString("D"),
            BaseRevision = state.BaseRevision.IsEmpty ? string.Empty : state.BaseRevision.Value.ToString("D"),
            DraftRevision = state.DraftRevision.Value.ToString("D"),
            HasChanges = state.Workspace.HasChanges,
        };

        foreach (var path in state.Workspace.DirtyDocuments)
        {
            message.DirtyDocuments.Add(path.ToString());
        }

        foreach (var hash in state.AssetHashes)
        {
            message.AssetHashes.Add(hash.ToHex());
        }

        return message;
    }

    private static Guid ParseWorkspaceId(string value) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id
            : throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.InvalidArgument,
                FormattableString.Invariant($"'{value}' is not a workspace identity."));
}
