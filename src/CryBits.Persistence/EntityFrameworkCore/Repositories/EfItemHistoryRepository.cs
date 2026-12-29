using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.EntityFrameworkCore.Infrastructure;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>The EF Core implementation of <see cref="IItemHistoryRepository"/>.</summary>
/// <remarks>
/// The ledger is append-only through this repository: rows are inserted in batches and only the explicit
/// retention prune deletes them. Reads are untracked and ordered by tick and identity so a trail or a day
/// is stable.
/// </remarks>
public sealed class EfItemHistoryRepository : IItemHistoryRepository
{
    private readonly CryBitsDbContext _context;

    /// <summary>Creates the repository over a provider scope.</summary>
    /// <param name="context">The context owned by the same unit of work.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfItemHistoryRepository(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Result> AppendBatchAsync(
        ImmutableArray<ItemHistoryRecord> records,
        CancellationToken cancellationToken = default
    )
    {
        if (records.IsDefaultOrEmpty)
        {
            return Result.Ok();
        }

        var entities = new List<ItemHistoryEntity>(records.Length);
        foreach (var record in records)
        {
            ArgumentNullException.ThrowIfNull(record);
            entities.Add(ToEntity(record));
        }

        try
        {
            _context.ItemHistory.AddRange(entities);
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            foreach (var entity in entities)
            {
                _context.Entry(entity).State = EntityState.Detached;
            }

            return Result.Ok();
        }
        catch (OperationCanceledException)
        {
            Detach(entities);
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            Detach(entities);
            return Result.Fail(StorageErrors.Map(exception, "Appending item history"));
        }
    }

    /// <inheritdoc />
    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByCharacterAsync(
        Guid characterId,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    ) =>
        QueryAsync(
            _context.ItemHistory.AsNoTracking().Where(row => row.CharacterId == characterId),
            from,
            to,
            cancellationToken
        );

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByTraceAsync(
        Guid traceId,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var rows = await _context
                .ItemHistory.AsNoTracking()
                .Where(row => row.TraceId == traceId)
                // The tick count restarts with the server, so it only orders rows written at the same moment.
                .OrderBy(row => row.OccurredAt)
                .ThenBy(row => row.Tick)
                .ThenBy(row => row.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return Map(rows);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<ItemHistoryRecord>>.Fail(
                StorageErrors.Map(exception, "Listing item history by trace")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByItemAsync(
        Guid itemId,
        int limit = 200,
        CancellationToken cancellationToken = default
    )
    {
        if (limit <= 0)
        {
            return Result<ImmutableArray<ItemHistoryRecord>>.Ok([]);
        }

        try
        {
            var rows = await _context
                .ItemHistory.AsNoTracking()
                .Where(row => row.ItemId == itemId)
                .OrderByDescending(row => row.OccurredAt)
                .ThenByDescending(row => row.Tick)
                .ThenByDescending(row => row.Id)
                .Take(limit)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            rows.Reverse();
            return Map(rows);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<ItemHistoryRecord>>.Fail(
                StorageErrors.Map(exception, "Listing item history by item")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByReferenceAsync(
        long reference,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var rows = await _context
                .ItemHistory.AsNoTracking()
                .Where(row => row.Reference == reference)
                .OrderBy(row => row.OccurredAt)
                .ThenBy(row => row.Tick)
                .ThenBy(row => row.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return Map(rows);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<ItemHistoryRecord>>.Fail(
                StorageErrors.Map(exception, "Listing item history by trade")
            );
        }
    }

    /// <inheritdoc />
    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListAllAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    ) => QueryAsync(_context.ItemHistory.AsNoTracking(), from, to, cancellationToken);

    /// <inheritdoc />
    public async Task<Result<ImmutableDictionary<(Guid CharacterId, Guid ItemId), Guid>>> GetLatestTracesAsync(
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var latest = await _context
                .ItemHistory.AsNoTracking()
                .GroupBy(row => new { row.CharacterId, row.ItemId })
                .Select(group =>
                    group
                        .OrderByDescending(row => row.OccurredAt)
                        .ThenByDescending(row => row.Tick)
                        .ThenByDescending(row => row.Id)
                        .Select(row => new
                        {
                            row.CharacterId,
                            row.ItemId,
                            row.TraceId,
                        })
                        .First()
                )
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var builder = ImmutableDictionary.CreateBuilder<(Guid CharacterId, Guid ItemId), Guid>();
            foreach (var row in latest)
            {
                builder[(row.CharacterId, row.ItemId)] = row.TraceId;
            }

            return Result<ImmutableDictionary<(Guid CharacterId, Guid ItemId), Guid>>.Ok(builder.ToImmutable());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableDictionary<(Guid CharacterId, Guid ItemId), Guid>>.Fail(
                StorageErrors.Map(exception, "Listing latest item history traces")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<int>> PruneBeforeAsync(
        DateTimeOffset cutoff,
        ItemHistoryKind? kind = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var query = _context.ItemHistory.Where(row => row.OccurredAt < cutoff);
            if (kind is { } only)
            {
                var value = (byte)only;
                query = query.Where(row => row.Kind == value);
            }

            var removed = await query.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            return Result<int>.Ok(removed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<int>.Fail(StorageErrors.Map(exception, "Pruning item history"));
        }
    }

    private static async Task<Result<ImmutableArray<ItemHistoryRecord>>> QueryAsync(
        IQueryable<ItemHistoryEntity> source,
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken cancellationToken
    )
    {
        try
        {
            if (from is { } lower)
            {
                source = source.Where(row => row.OccurredAt >= lower);
            }

            if (to is { } upper)
            {
                source = source.Where(row => row.OccurredAt <= upper);
            }

            var rows = await source
                .OrderBy(row => row.OccurredAt)
                .ThenBy(row => row.Tick)
                .ThenBy(row => row.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return Map(rows);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<ItemHistoryRecord>>.Fail(StorageErrors.Map(exception, "Listing item history"));
        }
    }

    private static Result<ImmutableArray<ItemHistoryRecord>> Map(List<ItemHistoryEntity> rows)
    {
        var records = ImmutableArray.CreateBuilder<ItemHistoryRecord>(rows.Count);
        foreach (var row in rows)
        {
            try
            {
                records.Add(ToRecord(row));
            }
            catch (ArgumentException exception)
            {
                return Result<ImmutableArray<ItemHistoryRecord>>.Fail(
                    PersistenceErrors.InvalidStateError(
                        $"Item history row {row.Id} violates a durable invariant: {exception.Message}"
                    )
                );
            }
        }

        return Result<ImmutableArray<ItemHistoryRecord>>.Ok(records.ToImmutable());
    }

    private static ItemHistoryEntity ToEntity(ItemHistoryRecord record) =>
        new()
        {
            Id = record.Id,
            TraceId = record.TraceId,
            OccurredAt = record.OccurredAt.ToUniversalTime(),
            Tick = record.Tick,
            Kind = (byte)record.Kind,
            Reason = record.Reason,
            IsMoney = record.IsMoney,
            CharacterId = record.CharacterId,
            OtherCharacterId = record.OtherCharacterId,
            ItemId = record.ItemId,
            Amount = record.Amount,
            Before = record.Before,
            After = record.After,
            Reference = record.Reference,
            GroundKey = record.GroundKey,
        };

    private static ItemHistoryRecord ToRecord(ItemHistoryEntity entity) =>
        new(
            entity.Id,
            entity.TraceId,
            entity.OccurredAt,
            entity.Tick,
            (ItemHistoryKind)entity.Kind,
            entity.Reason,
            entity.IsMoney,
            entity.CharacterId,
            entity.OtherCharacterId,
            entity.ItemId,
            entity.Amount,
            entity.Before,
            entity.After,
            entity.Reference,
            entity.GroundKey
        );

    private void Detach(List<ItemHistoryEntity> entities)
    {
        foreach (var entity in entities)
        {
            _context.Entry(entity).State = EntityState.Detached;
        }
    }
}
