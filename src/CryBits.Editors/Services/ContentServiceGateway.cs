using CryBits.Content.Catalogs;
using CryBits.Content.Client;
using CryBits.Content.Format.Reading;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Editors.Services;

/// <summary>
/// The gRPC-backed content service gateway.
/// </summary>
/// <remarks>
/// The class owns one <see cref="ContentServiceClient"/> and converts every service failure into a
/// small editor exception. It never leaks a service-contract type to a view model.
/// </remarks>
public sealed class ContentServiceGateway : IContentServiceGateway
{
    private readonly ContentServiceClient _client;
    private bool _disposed;

    /// <summary>Creates the gateway over a content tooling endpoint.</summary>
    /// <param name="options">The client options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ContentServiceGateway(ContentClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _client = new ContentServiceClient(options);
    }

    /// <inheritdoc />
    public async Task<ContentSnapshot> OpenBaseAsync(ContentRevision revision, CancellationToken ct = default)
    {
        try
        {
            if (revision.IsEmpty)
            {
                var live = await _client.ListRevisionsAsync(limit: 1, status: RevisionStatus.Live, ct: ct)
                    .ConfigureAwait(false);
                var record = live.Revisions.FirstOrDefault();
                if (record is null)
                {
                    return ContentSnapshot.Empty;
                }

                if (!Guid.TryParse(record.Revision, out var liveId) || liveId == Guid.Empty)
                {
                    throw new EditorContentServiceException(
                        ContentServiceErrorCodes.InvalidArgument,
                        "The content service returned an invalid live revision identity.");
                }

                revision = new ContentRevision(liveId);
            }

            using var buffer = new MemoryStream();
            await _client.DownloadBundleAsync(revision, buffer, ct).ConfigureAwait(false);
            var read = ContentBundleSnapshotReader.Read(
                buffer.ToArray(),
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                revision);

            return read.Success && read.Snapshot is not null
                ? read.Snapshot
                : throw new EditorContentServiceException(
                    ContentServiceErrorCodes.NotFound,
                    read.Error?.Message ?? "The published bundle could not be decoded.");
        }
        catch (ContentClientException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<EditorRevisionRecord> PublishDraftAsync(
        ContentRevision baseRevision,
        ContentRevision candidateRevision,
        IReadOnlyList<WorkspaceEdit> edits,
        IReadOnlyList<ContentHash> assetHashes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        ArgumentNullException.ThrowIfNull(assetHashes);

        if (baseRevision.IsEmpty)
        {
            throw new EditorContentServiceException(
                ContentServiceErrorCodes.InvalidArgument,
                "Publishing a workspace requires a live base revision. Bootstrap the first revision with the content CLI.");
        }

        try
        {
            var opened = await _client.OpenWorkspaceAsync(baseRevision, ct).ConfigureAwait(false);
            if (!Guid.TryParse(opened.WorkspaceId, out var workspaceId) || workspaceId == Guid.Empty)
            {
                throw new EditorContentServiceException(
                    ContentServiceErrorCodes.InvalidArgument,
                    "The content service returned an invalid workspace identity.");
            }

            await _client.SaveDraftAsync(workspaceId, baseRevision, edits, assetHashes, ct).ConfigureAwait(false);
            var published = await _client.PublishAsync(workspaceId, candidateRevision, ct).ConfigureAwait(false);
            return ToRecord(published);
        }
        catch (ContentClientException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<EditorRevisionRecord> PromoteAsync(ContentRevision revision, CancellationToken ct = default)
    {
        try
        {
            return ToRecord(await _client.PromoteAsync(revision, ct).ConfigureAwait(false));
        }
        catch (ContentClientException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<EditorRevisionRecord> RollbackAsync(ContentRevision revision, CancellationToken ct = default)
    {
        try
        {
            return ToRecord(await _client.RollbackAsync(revision, ct).ConfigureAwait(false));
        }
        catch (ContentClientException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        CancellationToken ct = default)
    {
        try
        {
            var reply = await _client.ListRevisionsAsync(limit: limit, ct: ct).ConfigureAwait(false);
            var records = new List<EditorRevisionRecord>(reply.Revisions.Count);
            foreach (var revision in reply.Revisions)
            {
                records.Add(ToRecord(revision));
            }

            return records;
        }
        catch (ContentClientException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _client.Dispose();
    }

    private static EditorRevisionRecord ToRecord(RevisionMessage message) =>
        new(
            ParseRevision(message.Revision),
            ParseRevision(message.ParentRevision),
            message.Status.ToString(),
            message.ValidationReportHash,
            message.CreatedBy,
            message.CreatedAt,
            message.Live || message.Status == RevisionStatus.Live);

    private static ContentRevision ParseRevision(string value) =>
        Guid.TryParse(value, out var id) ? new ContentRevision(id) : ContentRevision.Empty;

    private static Exception Translate(ContentClientException exception) =>
        exception.ErrorCode == ContentServiceErrorCodes.Conflict
            ? new EditorContentConflictException(exception.Message, exception)
            : new EditorContentServiceException(exception.ErrorCode, exception.Message, exception);
}
