using System.Collections.Immutable;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;

namespace CryBits.Persistence.Tests.Repositories.Fakes;

/// <summary>An in-memory content revision repository used to test the promotion and activation contract.</summary>
internal sealed class InMemoryContentRevisionRepository : IContentRevisionRepository
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, ContentRevisionRecord> _revisions = [];

    /// <summary>Seeds a revision directly, as an imported history row would be.</summary>
    /// <param name="revision">The revision to seed.</param>
    public void Seed(ContentRevisionRecord revision)
    {
        lock (_gate)
        {
            _revisions[revision.Id] = revision;
        }
    }

    /// <inheritdoc />
    public Task<Result<ContentRevisionRecord>> GetAsync(
        ContentRevision revision,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult(
                _revisions.TryGetValue(revision.Value, out var record)
                    ? Result<ContentRevisionRecord>.Ok(record)
                    : Result<ContentRevisionRecord>.Fail(
                        PersistenceErrors.NotFoundError($"No content revision has identity '{revision.Value}'.")
                    )
            );
        }
    }

    /// <inheritdoc />
    public Task<Result<ImmutableArray<ContentRevisionRecord>>> ListAsync(
        string? status,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (status is not null && !ContentRevisionStatus.IsKnown(status))
            {
                return Task.FromResult(
                    Result<ImmutableArray<ContentRevisionRecord>>.Fail(
                        PersistenceErrors.InvalidStateError($"'{status}' is not a defined revision status.")
                    )
                );
            }

            var revisions = _revisions
                .Values.Where(revision => status is null || revision.Status == status)
                .OrderByDescending(revision => revision.CreatedAt)
                .ThenBy(revision => revision.Id)
                .ToImmutableArray();

            return Task.FromResult(Result<ImmutableArray<ContentRevisionRecord>>.Ok(revisions));
        }
    }

    /// <inheritdoc />
    public Task<Result<ContentRevisionRecord>> PromoteAsync(
        ContentRevision revision,
        string status,
        DateTimeOffset promotedAt,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_revisions.TryGetValue(revision.Value, out var record))
            {
                return Task.FromResult(
                    Result<ContentRevisionRecord>.Fail(
                        PersistenceErrors.NotFoundError($"No content revision has identity '{revision.Value}'.")
                    )
                );
            }

            if (!ContentRevisionStatus.IsKnown(status))
            {
                return Task.FromResult(
                    Result<ContentRevisionRecord>.Fail(
                        PersistenceErrors.InvalidStateError($"'{status}' is not a defined revision status.")
                    )
                );
            }

            if (string.Equals(status, ContentRevisionStatus.Draft, StringComparison.Ordinal))
            {
                return Task.FromResult(
                    Result<ContentRevisionRecord>.Fail(
                        PersistenceErrors.InvalidStateError("A live revision cannot be demoted to a draft.")
                    )
                );
            }

            if (string.Equals(status, ContentRevisionStatus.Live, StringComparison.Ordinal))
            {
                return Task.FromResult(ActivateCore(record, promotedAt));
            }

            var promoted = Rebuild(record, status, promotedAt);
            _revisions[promoted.Id] = promoted;
            return Task.FromResult(Result<ContentRevisionRecord>.Ok(promoted));
        }
    }

    /// <inheritdoc />
    public Task<Result<ContentRevisionRecord>> ActivateAsync(
        Guid revisionId,
        DateTimeOffset activatedAt,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_revisions.TryGetValue(revisionId, out var record))
            {
                return Task.FromResult(
                    Result<ContentRevisionRecord>.Fail(
                        PersistenceErrors.NotFoundError($"No content revision has identity '{revisionId}'.")
                    )
                );
            }

            return Task.FromResult(ActivateCore(record, activatedAt));
        }
    }

    private Result<ContentRevisionRecord> ActivateCore(ContentRevisionRecord record, DateTimeOffset activatedAt)
    {
        if (record.IsLive)
        {
            return Result<ContentRevisionRecord>.Ok(record);
        }

        foreach (var candidate in _revisions.Values.Where(revision => revision.IsLive).ToArray())
        {
            var archived = Rebuild(candidate, ContentRevisionStatus.Archived, activatedAt);
            _revisions[archived.Id] = archived;
        }

        var live = Rebuild(record, ContentRevisionStatus.Live, activatedAt);
        _revisions[live.Id] = live;
        return Result<ContentRevisionRecord>.Ok(live);
    }

    private static ContentRevisionRecord Rebuild(
        ContentRevisionRecord record,
        string status,
        DateTimeOffset promotedAt
    ) => record.WithPromotion(status, promotedAt);
}
