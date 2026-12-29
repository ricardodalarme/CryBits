using System.Collections.Immutable;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.Records;

namespace CryBits.Persistence.Repositories;

/// <summary>
/// Durable content revision metadata and promotion history.
/// </summary>
/// <remarks>
/// <para>
/// Every member is asynchronous and cancellation-aware. Revision work belongs to the content service
/// and the server content agent; no member may be called on the simulation tick thread.
/// </para>
/// <para>
/// Promotion is a metadata change, not a content upload: the bundle already exists at
/// <see cref="ContentRevisionRecord.BundleUri"/>. An unknown status returns
/// <c>persistence.invalid_state</c>, as does a target status whose lifecycle metadata is
/// inconsistent (a draft with a promotion timestamp or a live revision without one).
/// </para>
/// <para>
/// At most one revision is <see cref="ContentRevisionStatus.Live"/>. <see cref="ActivateAsync"/>
/// archives the current live revision and promotes the new one in one unit of work;
/// <see cref="PromoteAsync"/> with the live status applies the same single-live rule, so a caller can
/// never expose two live revisions.
/// </para>
/// <para>Failure matrix:</para>
/// <list type="bullet">
///   <item><description><c>persistence.not_found</c>: the revision does not exist.</description></item>
///   <item><description><c>persistence.conflict</c>: a concurrent activation changed the live revision.</description></item>
///   <item><description><c>persistence.duplicate</c>: not applicable; revision identities are unique by construction.</description></item>
///   <item><description><c>persistence.invalid_state</c>: unknown status, invalid target lifecycle, or an identity that cannot be activated.</description></item>
///   <item><description><c>persistence.unavailable</c>: storage cannot be reached.</description></item>
///   <item><description><see cref="OperationCanceledException"/>: the supplied token is cancelled before the call completes.</description></item>
/// </list>
/// </remarks>
public interface IContentRevisionRepository
{
    /// <summary>Reads a revision by identity.</summary>
    /// <param name="revision">The revision identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The revision, or <c>persistence.not_found</c>.</returns>
    Task<Result<ContentRevisionRecord>> GetAsync(
        ContentRevision revision,
        CancellationToken cancellationToken = default
    );

    /// <summary>Lists revisions, newest first.</summary>
    /// <param name="status">An optional <see cref="ContentRevisionStatus"/> filter.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The matching revisions; empty when none match.</returns>
    Task<Result<ImmutableArray<ContentRevisionRecord>>> ListAsync(
        string? status,
        CancellationToken cancellationToken = default
    );

    /// <summary>Moves a revision to a new status.</summary>
    /// <param name="revision">The revision to promote.</param>
    /// <param name="status">The target <see cref="ContentRevisionStatus"/> name.</param>
    /// <param name="promotedAt">When the promotion happened.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The updated revision, <c>persistence.not_found</c> when it does not exist, or
    /// <c>persistence.invalid_state</c> when the status is unknown or the target lifecycle is invalid.
    /// </returns>
    /// <remarks>
    /// Promoting to <see cref="ContentRevisionStatus.Live"/> archives the previous live revision, so
    /// the result never contains two live revisions. Promoting to
    /// <see cref="ContentRevisionStatus.Draft"/> is rejected because a draft cannot carry
    /// <see cref="ContentRevisionRecord.PromotedAt"/>.
    /// </remarks>
    Task<Result<ContentRevisionRecord>> PromoteAsync(
        ContentRevision revision,
        string status,
        DateTimeOffset promotedAt,
        CancellationToken cancellationToken = default
    );

    /// <summary>Activates a revision as the single live revision.</summary>
    /// <param name="revisionId">The revision to activate.</param>
    /// <param name="activatedAt">When the activation happened.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The activated revision, <c>persistence.not_found</c> when it does not exist, or
    /// <c>persistence.invalid_state</c> when the revision cannot be live.
    /// </returns>
    /// <remarks>
    /// The current live revision is archived and the target is promoted in one unit of work. Activating
    /// the already-live revision is idempotent and returns it unchanged.
    /// </remarks>
    Task<Result<ContentRevisionRecord>> ActivateAsync(
        Guid revisionId,
        DateTimeOffset activatedAt,
        CancellationToken cancellationToken = default
    );
}
