using CryBits.Content.Catalogs;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Editors.Services;

/// <summary>
/// One revision record returned by the content service.
/// </summary>
/// <param name="Revision">The revision identity.</param>
/// <param name="ParentRevision">The revision this one was compiled from, or <see cref="ContentRevision.Empty"/>.</param>
/// <param name="Status">The lifecycle status text reported by the service.</param>
/// <param name="ValidationReportHash">The identity of the validation report promotion used.</param>
/// <param name="CreatedBy">The audit identity that published the revision.</param>
/// <param name="CreatedAt">The service timestamp of the publish.</param>
/// <param name="IsLive">Whether the revision is the live revision.</param>
public sealed record EditorRevisionRecord(
    ContentRevision Revision,
    ContentRevision ParentRevision,
    string Status,
    string ValidationReportHash,
    string CreatedBy,
    string CreatedAt,
    bool IsLive)
{
    /// <summary>A display line for the revision list.</summary>
    public string DisplayText =>
        FormattableString.Invariant(
            $"{Revision.Value:D} · {Status}{(IsLive ? " · live" : string.Empty)}");
}

/// <summary>
/// The typed port the editor uses to talk to the content tooling service.
/// </summary>
/// <remarks>
/// <para>
/// The gateway is the only editor object that knows about gRPC. It never exposes a server, protocol,
/// transport, simulation, or persistence type to a view model. Opening a base revision downloads and
/// decodes the published bundle; publishing opens a service-side draft, appends the current typed
/// edits, and lets the service compile and validate the revision, so asset materialization stays
/// authoritative.
/// </para>
/// <para>
/// Promotion and rollback are service operations only. The gateway never promotes as part of a
/// publish and never edits a live catalog.
/// </para>
/// </remarks>
public interface IContentServiceGateway : IDisposable
{
    /// <summary>Opens the immutable base snapshot of a revision.</summary>
    /// <param name="revision">The revision to open, or <see cref="ContentRevision.Empty"/> for live.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The decoded snapshot. An empty revision returns <see cref="ContentSnapshot.Empty"/>.</returns>
    /// <exception cref="EditorContentServiceException">The service or bundle cannot be read.</exception>
    Task<ContentSnapshot> OpenBaseAsync(ContentRevision revision, CancellationToken ct = default);

    /// <summary>Publishes the current typed draft through a service-side workspace.</summary>
    /// <param name="baseRevision">The revision the draft was edited against.</param>
    /// <param name="candidateRevision">
    /// The candidate revision, or <see cref="ContentRevision.Empty"/> to let the service allocate one.
    /// </param>
    /// <param name="edits">The current effective edits, in application order.</param>
    /// <param name="assetHashes">The assets the draft references.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The validated revision and service validation report. It is not live until it is explicitly promoted.</returns>
    /// <exception cref="EditorContentConflictException">The draft base is stale.</exception>
    /// <exception cref="EditorContentValidationException">The service validation found blocking errors.</exception>
    /// <exception cref="EditorContentServiceException">The service rejected or failed the publish.</exception>
    Task<EditorPublishReceipt> PublishDraftAsync(
        ContentRevision baseRevision,
        ContentRevision candidateRevision,
        IReadOnlyList<WorkspaceEdit> edits,
        IReadOnlyList<ContentHash> assetHashes,
        CancellationToken ct = default);

    /// <summary>Returns whether the content service already stores an asset payload.</summary>
    /// <param name="hash">The asset content hash.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the payload exists on the service.</returns>
    /// <exception cref="EditorContentServiceException">The service cannot answer the query.</exception>
    Task<bool> HasAssetAsync(ContentHash hash, CancellationToken ct = default);

    /// <summary>Streams one asset payload to the content service.</summary>
    /// <param name="hash">The content hash the payload must match.</param>
    /// <param name="content">The payload stream. The caller owns its lifetime.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the service stored the payload.</returns>
    /// <exception cref="EditorContentServiceException">The service rejected or failed the upload.</exception>
    /// <remarks>
    /// Uploading never publishes and never mutates the live revision. The service verifies the bytes
    /// against <paramref name="hash"/>; a mismatch is rejected without storing anything.
    /// </remarks>
    Task UploadAssetAsync(ContentHash hash, Stream content, CancellationToken ct = default);

    /// <summary>Promotes a validated revision to live through the content service.</summary>
    /// <param name="revision">The validated revision.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The promoted revision.</returns>
    /// <exception cref="EditorContentServiceException">The service rejected the promotion.</exception>
    Task<EditorRevisionRecord> PromoteAsync(ContentRevision revision, CancellationToken ct = default);

    /// <summary>Rolls back to a previous revision through the content service.</summary>
    /// <param name="revision">The revision to make live.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The promoted revision.</returns>
    /// <exception cref="EditorContentServiceException">The service rejected the rollback.</exception>
    Task<EditorRevisionRecord> RollbackAsync(ContentRevision revision, CancellationToken ct = default);

    /// <summary>Lists recent revisions newest first.</summary>
    /// <param name="limit">The maximum number of records.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The revision records.</returns>
    /// <exception cref="EditorContentServiceException">The service cannot list revisions.</exception>
    Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(int limit, CancellationToken ct = default);
}
