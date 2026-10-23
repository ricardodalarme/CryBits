using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.Models;
using System.Collections.Immutable;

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
/// <c>persistence.invalid_state</c>.
/// </para>
/// </remarks>
public interface IContentRevisionRepository
{
    /// <summary>Reads a revision by identity.</summary>
    /// <param name="revision">The revision identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The revision, or <c>persistence.not_found</c>.</returns>
    Task<Result<ContentRevisionRecord>> GetAsync(
        ContentRevision revision,
        CancellationToken cancellationToken = default);

    /// <summary>Lists revisions, newest first.</summary>
    /// <param name="status">An optional <see cref="ContentRevisionStatus"/> filter.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The matching revisions; empty when none match.</returns>
    Task<Result<ImmutableArray<ContentRevisionRecord>>> ListAsync(
        string? status,
        CancellationToken cancellationToken = default);

    /// <summary>Moves a revision to a new status.</summary>
    /// <param name="revision">The revision to promote.</param>
    /// <param name="status">The target <see cref="ContentRevisionStatus"/> name.</param>
    /// <param name="promotedAt">When the promotion happened.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The updated revision, <c>persistence.not_found</c> when it does not exist, or
    /// <c>persistence.invalid_state</c> when the status is unknown.
    /// </returns>
    Task<Result<ContentRevisionRecord>> PromoteAsync(
        ContentRevision revision,
        string status,
        DateTimeOffset promotedAt,
        CancellationToken cancellationToken = default);
}
