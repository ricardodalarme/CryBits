using CryBits.Content.Catalogs;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Editors.Services;

/// <summary>
/// A low-level content-service failure with the stable tooling error code.
/// </summary>
/// <remarks>
/// The transport translates gRPC failures into this editor-owned exception so the gateway can enforce
/// the conflict/validation policy without depending on <c>Grpc.Core</c> status types.
/// </remarks>
public sealed class EditorTransportException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="errorCode">The stable content error code.</param>
    /// <param name="message">The human-readable detail.</param>
    /// <param name="innerException">The underlying failure, or <see langword="null"/>.</param>
    public EditorTransportException(string errorCode, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
    }

    /// <summary>The stable content error code.</summary>
    public string ErrorCode { get; }
}

/// <summary>
/// The transport seam between <see cref="ContentServiceGateway"/> and the gRPC client.
/// </summary>
/// <remarks>
/// The interface speaks editor-owned types only. It exists so the gateway's conflict, validation, and
/// bundle-decode policy can be tested without a live content service, while the production adapter
/// remains the only object that knows about the <c>content.v1</c> contracts.
/// </remarks>
public interface IContentServiceTransport : IDisposable
{
    /// <summary>Lists recent revisions newest first.</summary>
    /// <param name="limit">The maximum number of records.</param>
    /// <param name="liveOnly">Whether only the live revision should be returned.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The revision records.</returns>
    Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        bool liveOnly,
        CancellationToken ct = default);

    /// <summary>Downloads a stored bundle.</summary>
    /// <param name="revision">The revision.</param>
    /// <param name="destination">The destination stream.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the bundle is written.</returns>
    Task DownloadBundleAsync(ContentRevision revision, Stream destination, CancellationToken ct = default);

    /// <summary>Opens a service-side workspace.</summary>
    /// <param name="baseRevision">The base revision.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The workspace identity.</returns>
    Task<Guid> OpenWorkspaceAsync(ContentRevision baseRevision, CancellationToken ct = default);

    /// <summary>Appends typed edits to a service-side workspace.</summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="baseRevision">The base revision the edits apply to.</param>
    /// <param name="edits">The edits to append.</param>
    /// <param name="assetHashes">The referenced asset hashes.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the draft is saved.</returns>
    Task SaveDraftAsync(
        Guid workspaceId,
        ContentRevision baseRevision,
        IReadOnlyList<WorkspaceEdit> edits,
        IReadOnlyList<ContentHash> assetHashes,
        CancellationToken ct = default);

    /// <summary>Reads the service validation report of a draft.</summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The service diagnostics.</returns>
    Task<ImmutableArray<Diagnostic>> ValidateDraftAsync(Guid workspaceId, CancellationToken ct = default);

    /// <summary>Returns whether the content service already stores an asset payload.</summary>
    /// <param name="hash">The asset content hash.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the payload exists on the service.</returns>
    Task<bool> HasAssetAsync(ContentHash hash, CancellationToken ct = default);

    /// <summary>Streams one asset payload to the content service.</summary>
    /// <param name="hash">The content hash the payload must match.</param>
    /// <param name="content">The payload stream.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the service stored the payload.</returns>
    Task UploadAssetAsync(ContentHash hash, Stream content, CancellationToken ct = default);

    /// <summary>Publishes a service-side workspace.</summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="candidateRevision">The candidate revision, or empty to let the service allocate one.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The stored revision.</returns>
    Task<EditorRevisionRecord> PublishAsync(
        Guid workspaceId,
        ContentRevision candidateRevision,
        CancellationToken ct = default);

    /// <summary>Promotes a validated revision.</summary>
    /// <param name="revision">The revision.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The promoted revision.</returns>
    Task<EditorRevisionRecord> PromoteAsync(ContentRevision revision, CancellationToken ct = default);

    /// <summary>Rolls back to a previous revision.</summary>
    /// <param name="revision">The revision.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The promoted revision.</returns>
    Task<EditorRevisionRecord> RollbackAsync(ContentRevision revision, CancellationToken ct = default);
}
