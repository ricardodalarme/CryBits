using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using System.Collections.Immutable;

namespace CryBits.Persistence.Tests.Repositories.Fakes;

/// <summary>An in-memory content revision repository used to test the promotion contract.</summary>
internal sealed class InMemoryContentRevisionRepository : IContentRevisionRepository
{
    private readonly Dictionary<Guid, ContentRevisionRecord> _revisions = [];

    /// <summary>Seeds a revision directly, as an imported history row would be.</summary>
    /// <param name="revision">The revision to seed.</param>
    public void Seed(ContentRevisionRecord revision) => _revisions[revision.Id] = revision;

    /// <inheritdoc />
    public Task<Result<ContentRevisionRecord>> GetAsync(
        ContentRevision revision,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(
            _revisions.TryGetValue(revision.Value, out var record)
                ? Result<ContentRevisionRecord>.Ok(record)
                : Result<ContentRevisionRecord>.Fail(
                    PersistenceErrors.NotFoundError($"No content revision has identity '{revision.Value}'.")));
    }

    /// <inheritdoc />
    public Task<Result<ImmutableArray<ContentRevisionRecord>>> ListAsync(
        string? status,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (status is not null && !ContentRevisionStatus.IsKnown(status))
        {
            return Task.FromResult(
                Result<ImmutableArray<ContentRevisionRecord>>.Fail(
                    PersistenceErrors.InvalidStateError($"'{status}' is not a defined revision status.")));
        }

        var revisions = _revisions.Values
            .Where(revision => status is null || revision.Status == status)
            .OrderByDescending(revision => revision.CreatedAt)
            .ThenBy(revision => revision.Id)
            .ToImmutableArray();

        return Task.FromResult(Result<ImmutableArray<ContentRevisionRecord>>.Ok(revisions));
    }

    /// <inheritdoc />
    public Task<Result<ContentRevisionRecord>> PromoteAsync(
        ContentRevision revision,
        string status,
        DateTimeOffset promotedAt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_revisions.TryGetValue(revision.Value, out var record))
        {
            return Task.FromResult(
                Result<ContentRevisionRecord>.Fail(
                    PersistenceErrors.NotFoundError($"No content revision has identity '{revision.Value}'.")));
        }

        if (!ContentRevisionStatus.IsKnown(status))
        {
            return Task.FromResult(
                Result<ContentRevisionRecord>.Fail(
                    PersistenceErrors.InvalidStateError($"'{status}' is not a defined revision status.")));
        }

        var promoted = record with { Status = status, PromotedAt = promotedAt };
        _revisions[revision.Value] = promoted;
        return Task.FromResult(Result<ContentRevisionRecord>.Ok(promoted));
    }
}
