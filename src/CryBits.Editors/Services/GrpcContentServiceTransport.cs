using CryBits.Content.Client;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Editors.Services;

/// <summary>
/// The production transport over <see cref="ContentServiceClient"/>.
/// </summary>
/// <remarks>
/// This is the only editor type that calls the gRPC client directly. Every failure is translated to an
/// <see cref="EditorTransportException"/> so the gateway owns conflict and validation policy.
/// </remarks>
public sealed class GrpcContentServiceTransport : IContentServiceTransport
{
    private readonly ContentServiceClient _client;
    private bool _disposed;

    /// <summary>Creates the transport.</summary>
    /// <param name="options">The client options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public GrpcContentServiceTransport(ContentClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _client = new ContentServiceClient(options);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        bool liveOnly,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        var reply = await ExecuteAsync(
                () => _client.ListRevisionsAsync(
                    limit: limit,
                    status: liveOnly ? RevisionStatus.Live : null,
                    ct: ct))
            .ConfigureAwait(false);

        var records = new List<EditorRevisionRecord>(reply.Revisions.Count);
        foreach (var revision in reply.Revisions)
        {
            records.Add(ContentServiceMapping.ToRecord(revision));
        }

        return records;
    }

    /// <inheritdoc />
    public async Task DownloadBundleAsync(
        ContentRevision revision,
        Stream destination,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        try
        {
            await _client.DownloadBundleAsync(revision, destination, ct).ConfigureAwait(false);
        }
        catch (ContentClientException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<Guid> OpenWorkspaceAsync(ContentRevision baseRevision, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        var opened = await ExecuteAsync(() => _client.OpenWorkspaceAsync(baseRevision, ct)).ConfigureAwait(false);
        return Guid.TryParse(opened.WorkspaceId, out var id) && id != Guid.Empty
            ? id
            : throw new EditorTransportException(
                ContentServiceErrorCodes.InvalidArgument,
                "The content service returned an invalid workspace identity.");
    }

    /// <inheritdoc />
    public async Task SaveDraftAsync(
        Guid workspaceId,
        ContentRevision baseRevision,
        IReadOnlyList<WorkspaceEdit> edits,
        IReadOnlyList<ContentHash> assetHashes,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        await ExecuteAsync(
                () => _client.SaveDraftAsync(workspaceId, baseRevision, edits, assetHashes, ct))
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ImmutableArray<Diagnostic>> ValidateDraftAsync(
        Guid workspaceId,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        var report = await ExecuteAsync(() => _client.ValidateDraftAsync(workspaceId, ct))
            .ConfigureAwait(false);
        return ContentServiceMapping.ToDiagnostics(report);
    }

    /// <inheritdoc />
    public async Task<bool> HasAssetAsync(ContentHash hash, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return await ExecuteAsync(() => _client.HasAssetAsync(hash, ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UploadAssetAsync(ContentHash hash, Stream content, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        await ExecuteAsync(async () =>
        {
            _ = await _client.UploadAssetAsync(hash, content, ct).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<EditorRevisionRecord> PublishAsync(
        Guid workspaceId,
        ContentRevision candidateRevision,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        var revision = await ExecuteAsync(() => _client.PublishAsync(workspaceId, candidateRevision, ct))
            .ConfigureAwait(false);
        return ContentServiceMapping.ToRecord(revision);
    }

    /// <inheritdoc />
    public async Task<EditorRevisionRecord> PromoteAsync(
        ContentRevision revision,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return ContentServiceMapping.ToRecord(
            await ExecuteAsync(() => _client.PromoteAsync(revision, ct)).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<EditorRevisionRecord> RollbackAsync(
        ContentRevision revision,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return ContentServiceMapping.ToRecord(
            await ExecuteAsync(() => _client.RollbackAsync(revision, ct)).ConfigureAwait(false));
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

    private static async Task<T> ExecuteAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (ContentClientException exception)
        {
            throw Translate(exception);
        }
    }

    private static EditorTransportException Translate(ContentClientException exception) =>
        new(exception.ErrorCode, exception.Message, exception);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
