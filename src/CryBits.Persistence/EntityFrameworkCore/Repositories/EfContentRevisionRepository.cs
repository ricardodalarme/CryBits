using System.Collections.Immutable;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Mapping;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>
/// The EF Core implementation of <see cref="IContentRevisionRepository"/>.
/// </summary>
/// <remarks>
/// <para>
/// The single-live rule is enforced twice: a filtered unique index makes two live rows impossible, and
/// every promotion archives the previous live revision in the same transaction before promoting the
/// target.
/// </para>
/// <para>
/// A promotion is guarded by the status the caller read, so a concurrent activation that already moved
/// the revision fails with <c>persistence.conflict</c> instead of silently overwriting the history. The
/// archive of the previous live revision is written in the same atomic scope: when the guard loses, or
/// the caller already owns a transaction, a savepoint rolls the archive back so history cannot be left
/// half-applied.
/// </para>
/// </remarks>
public sealed class EfContentRevisionRepository : IContentRevisionRepository
{
    private readonly CryBitsDbContext _context;

    /// <summary>Creates the repository over a provider scope.</summary>
    /// <param name="context">The context owned by the same unit of work.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfContentRevisionRepository(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Result<ContentRevisionRecord>> GetAsync(
        ContentRevision revision,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var entity = await _context
                .ContentRevisions.AsNoTracking()
                .SingleOrDefaultAsync(value => value.Id == revision.Value, cancellationToken)
                .ConfigureAwait(false);

            return entity is null
                ? Result<ContentRevisionRecord>.Fail(
                    PersistenceErrors.NotFoundError($"Content revision {revision.Value} does not exist.")
                )
                : RecordMapping.ToRecord(entity);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<ContentRevisionRecord>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Reading a content revision")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<ContentRevisionRecord>>> ListAsync(
        string? status,
        CancellationToken cancellationToken = default
    )
    {
        if (status is not null && !ContentRevisionStatus.IsKnown(status))
        {
            return Result<ImmutableArray<ContentRevisionRecord>>.Fail(
                PersistenceErrors.InvalidStateError($"'{status}' is not a defined content revision status.")
            );
        }

        try
        {
            var query = _context.ContentRevisions.AsNoTracking();
            if (status is not null)
            {
                query = query.Where(revision => revision.Status == status);
            }

            var entities = await query
                .OrderByDescending(revision => revision.CreatedAt)
                .ThenByDescending(revision => revision.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var records = ImmutableArray.CreateBuilder<ContentRevisionRecord>(entities.Count);
            foreach (var entity in entities)
            {
                var record = RecordMapping.ToRecord(entity);
                if (record.IsFailure)
                {
                    return Result<ImmutableArray<ContentRevisionRecord>>.Fail(record.Error);
                }

                records.Add(record.Value);
            }

            return Result<ImmutableArray<ContentRevisionRecord>>.Ok(records.ToImmutable());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<ContentRevisionRecord>>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Listing content revisions")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<ContentRevisionRecord>> PromoteAsync(
        ContentRevision revision,
        string status,
        DateTimeOffset promotedAt,
        CancellationToken cancellationToken = default
    )
    {
        if (!ContentRevisionStatus.IsKnown(status))
        {
            return Result<ContentRevisionRecord>.Fail(
                PersistenceErrors.InvalidStateError($"'{status}' is not a defined content revision status.")
            );
        }

        try
        {
            return await Infrastructure
                .AtomicScope.RunAsync(
                    _context,
                    async token =>
                    {
                        var current = await _context
                            .ContentRevisions.AsNoTracking()
                            .SingleOrDefaultAsync(value => value.Id == revision.Value, token)
                            .ConfigureAwait(false);

                        if (current is null)
                        {
                            return Result<ContentRevisionRecord>.Fail(
                                PersistenceErrors.NotFoundError($"Content revision {revision.Value} does not exist.")
                            );
                        }

                        var stored = RecordMapping.ToRecord(current);
                        if (stored.IsFailure)
                        {
                            return Result<ContentRevisionRecord>.Fail(stored.Error);
                        }

                        ContentRevisionRecord promoted;
                        try
                        {
                            promoted = stored.Value.WithPromotion(status, promotedAt.ToUniversalTime());
                        }
                        catch (ArgumentException exception)
                        {
                            return Result<ContentRevisionRecord>.Fail(
                                PersistenceErrors.InvalidStateError(exception.Message)
                            );
                        }

                        if (promoted.IsLive)
                        {
                            await ArchiveOtherLiveAsync(revision.Value, promotedAt, token).ConfigureAwait(false);
                        }

                        var affected = await _context
                            .ContentRevisions.Where(value =>
                                value.Id == revision.Value && value.Status == current.Status
                            )
                            .ExecuteUpdateAsync(
                                setters =>
                                    setters
                                        .SetProperty(value => value.Status, promoted.Status)
                                        .SetProperty(value => value.PromotedAt, promoted.PromotedAt),
                                token
                            )
                            .ConfigureAwait(false);

                        if (affected == 0)
                        {
                            return Result<ContentRevisionRecord>.Fail(
                                PersistenceErrors.ConflictError(
                                    $"Content revision {revision.Value} was promoted by another writer."
                                )
                            );
                        }

                        return await ReadAsync(revision.Value, token).ConfigureAwait(false);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            var error = Infrastructure.StorageErrors.Map(exception, "Promoting a content revision");
            return Result<ContentRevisionRecord>.Fail(
                error.Code == PersistenceErrors.Duplicate
                    ? PersistenceErrors.ConflictError("Another content revision was activated at the same time.")
                    : error
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<ContentRevisionRecord>> ActivateAsync(
        Guid revisionId,
        DateTimeOffset activatedAt,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await Infrastructure
                .AtomicScope.RunAsync(
                    _context,
                    async token =>
                    {
                        var current = await _context
                            .ContentRevisions.AsNoTracking()
                            .SingleOrDefaultAsync(value => value.Id == revisionId, token)
                            .ConfigureAwait(false);

                        if (current is null)
                        {
                            return Result<ContentRevisionRecord>.Fail(
                                PersistenceErrors.NotFoundError($"Content revision {revisionId} does not exist.")
                            );
                        }

                        var record = RecordMapping.ToRecord(current);
                        if (record.IsFailure)
                        {
                            return Result<ContentRevisionRecord>.Fail(record.Error);
                        }

                        if (record.Value.IsLive)
                        {
                            return record;
                        }

                        if (string.Equals(record.Value.Status, ContentRevisionStatus.Draft, StringComparison.Ordinal))
                        {
                            return Result<ContentRevisionRecord>.Fail(
                                PersistenceErrors.InvalidStateError(
                                    $"Content revision {revisionId} is a draft and cannot be activated."
                                )
                            );
                        }

                        await ArchiveOtherLiveAsync(revisionId, activatedAt, token).ConfigureAwait(false);

                        var affected = await _context
                            .ContentRevisions.Where(value => value.Id == revisionId && value.Status == current.Status)
                            .ExecuteUpdateAsync(
                                setters =>
                                    setters
                                        .SetProperty(value => value.Status, ContentRevisionStatus.Live)
                                        .SetProperty(value => value.PromotedAt, activatedAt.ToUniversalTime()),
                                token
                            )
                            .ConfigureAwait(false);

                        if (affected == 0)
                        {
                            return Result<ContentRevisionRecord>.Fail(
                                PersistenceErrors.ConflictError(
                                    $"Content revision {revisionId} was changed by another writer."
                                )
                            );
                        }

                        return await ReadAsync(revisionId, token).ConfigureAwait(false);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            var error = Infrastructure.StorageErrors.Map(exception, "Activating a content revision");
            return Result<ContentRevisionRecord>.Fail(
                error.Code == PersistenceErrors.Duplicate
                    ? PersistenceErrors.ConflictError("Another content revision was activated at the same time.")
                    : error
            );
        }
    }

    private async Task ArchiveOtherLiveAsync(
        Guid revisionId,
        DateTimeOffset archivedAt,
        CancellationToken cancellationToken
    ) =>
        await _context
            .ContentRevisions.Where(value => value.Status == ContentRevisionStatus.Live && value.Id != revisionId)
            .ExecuteUpdateAsync(
                setters =>
                    setters
                        .SetProperty(value => value.Status, ContentRevisionStatus.Archived)
                        .SetProperty(value => value.PromotedAt, archivedAt.ToUniversalTime()),
                cancellationToken
            )
            .ConfigureAwait(false);

    private async Task<Result<ContentRevisionRecord>> ReadAsync(Guid revisionId, CancellationToken cancellationToken)
    {
        var entity = await _context
            .ContentRevisions.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == revisionId, cancellationToken)
            .ConfigureAwait(false);

        return entity is null
            ? Result<ContentRevisionRecord>.Fail(
                PersistenceErrors.NotFoundError($"Content revision {revisionId} does not exist.")
            )
            : RecordMapping.ToRecord(entity);
    }
}
