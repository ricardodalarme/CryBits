using CryBits.Content.Service.Content;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Hosting;
using CryBits.Content.Store;
using CryBits.Core.Ids;
using Google.Protobuf;
using Grpc.Core;
using RevisionState = CryBits.Content.Service.Persistence.RevisionStatus;

namespace CryBits.Content.Service.Grpc;

/// <summary>Implements the revision lifecycle and watch protocol.</summary>
/// <remarks>
/// Publication and promotion are separated by role: an editor may publish a draft, but only a
/// publisher may change what is live. Watchers receive a snapshot of the current live revision on
/// connect and every lifecycle event afterwards.
/// </remarks>
public sealed class RevisionsGrpcService : Revisions.RevisionsBase
{
    private const int BundleChunkSize = 64 * 1024;

    private readonly ContentPublishService _publish;
    private readonly RevisionWatchHub _watch;
    private readonly IContentBundleStore _bundles;
    private readonly TimeProvider _time;

    /// <summary>Creates the revisions service.</summary>
    /// <param name="publish">The publish service.</param>
    /// <param name="watch">The watch hub.</param>
    /// <param name="bundles">The bundle store.</param>
    /// <param name="time">The clock.</param>
    public RevisionsGrpcService(
        ContentPublishService publish,
        RevisionWatchHub watch,
        IContentBundleStore bundles,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(publish);
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(bundles);
        ArgumentNullException.ThrowIfNull(time);

        _publish = publish;
        _watch = watch;
        _bundles = bundles;
        _time = time;
    }

    /// <inheritdoc />
    public override async Task<ListRevisionsReply> List(
        ListRevisionsRequest request,
        ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Listing revisions requires the content editor role.");
        var result = await _publish.ListAsync(
            request.Page?.Offset ?? 0,
            request.Page?.Limit ?? 50,
            MapStatus(request.Status),
            context.CancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            throw ContentGrpcErrors.From(result.Error);
        }

        var reply = new ListRevisionsReply { Total = result.Value.Total };
        foreach (var revision in result.Value.Revisions)
        {
            reply.Revisions.Add(ContentGrpcMapper.ToProto(revision));
        }

        return reply;
    }

    /// <inheritdoc />
    public override async Task<RevisionMessage> Get(GetRevisionRequest request, ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Reading a revision requires the content editor role.");
        var revision = ParseRevision(request.Revision);
        var result = await _publish.GetAsync(revision, context.CancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? ContentGrpcMapper.ToProto(result.Value)
            : throw ContentGrpcErrors.From(result.Error);
    }

    /// <inheritdoc />
    public override async Task<PublishRevisionReply> Publish(
        PublishRevisionRequest request,
        ServerCallContext context)
    {
        var principal = ContentCaller.Require(context, static caller => caller.CanPublish, "Publishing requires the content publisher role.");

        if (!Guid.TryParse(request.WorkspaceId, out var workspaceId) || workspaceId == Guid.Empty)
        {
            throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.InvalidArgument,
                FormattableString.Invariant($"'{request.WorkspaceId}' is not a workspace identity."));
        }

        var revision = ContentRevision.Empty;
        if (!string.IsNullOrWhiteSpace(request.Revision))
        {
            revision = ParseRevision(request.Revision);
        }

        var result = await _publish.PublishAsync(
            workspaceId,
            revision,
            principal.Actor,
            context.CancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? new PublishRevisionReply { Revision = ContentGrpcMapper.ToProto(result.Value) }
            : throw ContentGrpcErrors.From(result.Error);
    }

    /// <inheritdoc />
    public override async Task<PublishRevisionReply> PublishBundle(
        PublishBundleRequest request,
        ServerCallContext context)
    {
        var principal = ContentCaller.Require(context, static caller => caller.CanPublish, "Publishing requires the content publisher role.");
        var revision = ParseRevision(request.Revision);
        var parent = ContentRevision.Empty;
        if (!string.IsNullOrWhiteSpace(request.ParentRevision))
        {
            parent = ParseRevision(request.ParentRevision);
        }

        var result = await _publish.PublishBundleAsync(
            revision,
            parent,
            request.Bundle.Memory,
            principal.Actor,
            context.CancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? new PublishRevisionReply { Revision = ContentGrpcMapper.ToProto(result.Value) }
            : throw ContentGrpcErrors.From(result.Error);
    }

    /// <inheritdoc />
    public override Task<RevisionMessage> Promote(PromoteRevisionRequest request, ServerCallContext context) =>
        PromoteCoreAsync(request.Revision, rollback: false, context);

    /// <inheritdoc />
    public override Task<RevisionMessage> Rollback(RollbackRevisionRequest request, ServerCallContext context) =>
        PromoteCoreAsync(request.Revision, rollback: true, context);

    /// <inheritdoc />
    public override async Task Watch(
        WatchRevisionsRequest request,
        IServerStreamWriter<RevisionChangeMessage> responseStream,
        ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Watching revisions requires the content editor role.");

        var after = ContentRevision.Empty;
        if (!string.IsNullOrWhiteSpace(request.AfterRevision) &&
            !ContentGrpcMapper.TryParseRevision(request.AfterRevision, out after, out var error))
        {
            throw ContentGrpcErrors.Create(ContentServiceErrorCodes.InvalidArgument, error);
        }

        // Subscribe before reading the pointer so a promotion racing this snapshot is queued.
        // A non-empty after_revision replays the bounded live-event history instead.
        var (id, reader) = _watch.Subscribe(after);
        try
        {
            if (after.IsEmpty)
            {
                var current = await _publish.GetLiveAsync(context.CancellationToken).ConfigureAwait(false);
                if (current.IsSuccess)
                {
                    await responseStream.WriteAsync(
                        new RevisionChangeMessage
                        {
                            Change = "promoted",
                            Revision = current.Value.Revision.Value.ToString("D"),
                            PreviousLive = string.Empty,
                            At = _time.GetUtcNow().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                        },
                        context.CancellationToken).ConfigureAwait(false);
                }
            }

            await foreach (var change in reader.ReadAllAsync(context.CancellationToken).ConfigureAwait(false))
            {
                await responseStream.WriteAsync(
                    new RevisionChangeMessage
                    {
                        Change = change.Change,
                        Revision = change.Revision.Value.ToString("D"),
                        PreviousLive = change.PreviousLive.IsEmpty ? string.Empty : change.PreviousLive.Value.ToString("D"),
                        At = change.At.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                    },
                    context.CancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // A disconnected watcher is a normal end of stream.
        }
        finally
        {
            _watch.Unsubscribe(id);
        }
    }

    /// <inheritdoc />
    public override async Task DownloadBundle(
        GetRevisionRequest request,
        IServerStreamWriter<BundleChunk> responseStream,
        ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Downloading a bundle requires the content editor role.");
        var revision = ParseRevision(request.Revision);
        var bytes = await _bundles.GetAsync(revision, context.CancellationToken).ConfigureAwait(false);
        if (bytes.IsFailure)
        {
            throw ContentGrpcErrors.From(bytes.Error);
        }

        var offset = 0;
        while (offset < bytes.Value.Length)
        {
            var length = Math.Min(BundleChunkSize, bytes.Value.Length - offset);
            await responseStream.WriteAsync(
                new BundleChunk { Data = ByteString.CopyFrom(bytes.Value.Span.Slice(offset, length)) },
                context.CancellationToken).ConfigureAwait(false);
            offset += length;
        }
    }

    private async Task<RevisionMessage> PromoteCoreAsync(
        string revisionValue,
        bool rollback,
        ServerCallContext context)
    {
        var principal = ContentCaller.Require(context, static caller => caller.CanPromote, "Promoting a revision requires the content publisher role.");
        var revision = ParseRevision(revisionValue);
        var result = await _publish.PromoteAsync(
            revision,
            principal.Actor,
            rollback,
            context.CancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? ContentGrpcMapper.ToProto(result.Value)
            : throw ContentGrpcErrors.From(result.Error);
    }

    private static RevisionState? MapStatus(RevisionStatus status) =>
        status switch
        {
            RevisionStatus.Validated => RevisionState.Validated,
            RevisionStatus.Live => RevisionState.Live,
            RevisionStatus.Archived => RevisionState.Archived,
            RevisionStatus.Failed => RevisionState.Failed,
            _ => null,
        };

    private static ContentRevision ParseRevision(string value)
    {
        if (!ContentGrpcMapper.TryParseRevision(value, out var revision, out var error) || revision.IsEmpty)
        {
            throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.InvalidArgument,
                string.IsNullOrEmpty(error) ? "A non-empty revision is required." : error);
        }

        return revision;
    }
}
