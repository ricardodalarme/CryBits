using CryBits.Content.Catalogs;
using CryBits.Content.Client;
using CryBits.Content.Format.Reading;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Editors.Services;

/// <summary>
/// The content-service gateway.
/// </summary>
/// <remarks>
/// <para>
/// The gateway owns the editor's publish policy: it resolves the live base, decodes the published
/// bundle, fetches the service validation report before publishing, and translates the stable tooling
/// error codes into the small editor exceptions. The transport owns the gRPC contract details.
/// </para>
/// <para>
/// It never promotes as part of a publish and never mutates a live catalog.
/// </para>
/// </remarks>
public sealed class ContentServiceGateway : IContentServiceGateway
{
    private readonly IContentServiceTransport _transport;
    private bool _disposed;

    /// <summary>Creates the gateway over a content tooling endpoint.</summary>
    /// <param name="options">The client options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ContentServiceGateway(ContentClientOptions options)
        : this(new GrpcContentServiceTransport(options))
    {
    }

    /// <summary>Creates the gateway over an explicit transport.</summary>
    /// <param name="transport">The transport.</param>
    /// <exception cref="ArgumentNullException"><paramref name="transport"/> is <see langword="null"/>.</exception>
    public ContentServiceGateway(IContentServiceTransport transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _transport = transport;
    }

    /// <inheritdoc />
    public async Task<ContentSnapshot> OpenBaseAsync(ContentRevision revision, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        try
        {
            if (revision.IsEmpty)
            {
                var live = await _transport.ListRevisionsAsync(1, liveOnly: true, ct).ConfigureAwait(false);
                var record = live.FirstOrDefault();
                if (record is null)
                {
                    return ContentSnapshot.Empty;
                }

                if (record.Revision.IsEmpty)
                {
                    throw new EditorContentServiceException(
                        ContentServiceErrorCodes.InvalidArgument,
                        "The content service returned an invalid live revision identity.");
                }

                revision = record.Revision;
            }

            using var buffer = new MemoryStream();
            await _transport.DownloadBundleAsync(revision, buffer, ct).ConfigureAwait(false);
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
        catch (EditorTransportException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<EditorPublishReceipt> PublishDraftAsync(
        ContentRevision baseRevision,
        ContentRevision candidateRevision,
        IReadOnlyList<WorkspaceEdit> edits,
        IReadOnlyList<ContentHash> assetHashes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        ArgumentNullException.ThrowIfNull(assetHashes);
        ThrowIfDisposed();

        if (baseRevision.IsEmpty)
        {
            throw new EditorContentServiceException(
                ContentServiceErrorCodes.InvalidArgument,
                "Publishing a workspace requires a live base revision. Bootstrap the first revision with the content CLI.");
        }

        var workspaceId = Guid.Empty;
        try
        {
            workspaceId = await _transport.OpenWorkspaceAsync(baseRevision, ct).ConfigureAwait(false);
            await _transport
                .SaveDraftAsync(workspaceId, baseRevision, edits, assetHashes, ct)
                .ConfigureAwait(false);

            var diagnostics = await _transport.ValidateDraftAsync(workspaceId, ct).ConfigureAwait(false);
            if (diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            {
                throw new EditorContentValidationException(
                    "The service validation found blocking errors.",
                    diagnostics);
            }

            var revision = await _transport
                .PublishAsync(workspaceId, candidateRevision, ct)
                .ConfigureAwait(false);
            return new EditorPublishReceipt(revision, diagnostics);
        }
        catch (EditorContentValidationException)
        {
            throw;
        }
        catch (EditorTransportException exception) when (
            exception.ErrorCode == ContentServiceErrorCodes.ValidationFailed)
        {
            var diagnostics = await TryReadDiagnosticsAsync(workspaceId, ct).ConfigureAwait(false);
            throw new EditorContentValidationException(exception.Message, diagnostics);
        }
        catch (EditorTransportException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<bool> HasAssetAsync(ContentHash hash, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        try
        {
            return await _transport.HasAssetAsync(hash, ct).ConfigureAwait(false);
        }
        catch (EditorTransportException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task UploadAssetAsync(ContentHash hash, Stream content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ThrowIfDisposed();
        try
        {
            await _transport.UploadAssetAsync(hash, content, ct).ConfigureAwait(false);
        }
        catch (EditorTransportException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<EditorRevisionRecord> PromoteAsync(ContentRevision revision, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        try
        {
            return await _transport.PromoteAsync(revision, ct).ConfigureAwait(false);
        }
        catch (EditorTransportException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<EditorRevisionRecord> RollbackAsync(ContentRevision revision, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        try
        {
            return await _transport.RollbackAsync(revision, ct).ConfigureAwait(false);
        }
        catch (EditorTransportException exception)
        {
            throw Translate(exception);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        try
        {
            return await _transport.ListRevisionsAsync(limit, liveOnly: false, ct).ConfigureAwait(false);
        }
        catch (EditorTransportException exception)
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
        _transport.Dispose();
    }

    private async Task<ImmutableArray<Diagnostic>> TryReadDiagnosticsAsync(
        Guid workspaceId,
        CancellationToken ct)
    {
        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        try
        {
            return await _transport.ValidateDraftAsync(workspaceId, ct).ConfigureAwait(false);
        }
        catch (EditorTransportException)
        {
            return [];
        }
    }

    private static Exception Translate(EditorTransportException exception) =>
        exception.ErrorCode == ContentServiceErrorCodes.Conflict
            ? new EditorContentConflictException(exception.Message, exception)
            : new EditorContentServiceException(exception.ErrorCode, exception.Message, exception);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
