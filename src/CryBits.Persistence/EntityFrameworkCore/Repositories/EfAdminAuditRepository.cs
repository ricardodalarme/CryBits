using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.EntityFrameworkCore.Infrastructure;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>The EF Core implementation of <see cref="IAdminAuditRepository"/>.</summary>
public sealed class EfAdminAuditRepository : IAdminAuditRepository
{
    private readonly CryBitsDbContext _context;

    /// <summary>Creates the repository over a provider scope.</summary>
    /// <param name="context">The context owned by the same unit of work.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfAdminAuditRepository(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Result> RecordAsync(AdminAuditRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var entity = new AdminAuditEntity
        {
            Id = record.Id,
            OccurredAt = record.OccurredAt.ToUniversalTime(),
            Requester = record.Requester,
            RequesterAccountId = record.RequesterAccountId,
            Role = record.Role,
            RoleId = record.RoleId,
            RoleName = record.RoleName,
            Command = record.Command,
            Target = record.Target,
            Outcome = record.Outcome,
            ErrorCode = record.ErrorCode,
        };

        try
        {
            _context.AdminAudit.Add(entity);
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _context.Entry(entity).State = EntityState.Detached;
            return Result.Ok();
        }
        catch (OperationCanceledException)
        {
            _context.Entry(entity).State = EntityState.Detached;
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            _context.Entry(entity).State = EntityState.Detached;
            return Result.Fail(StorageErrors.Map(exception, "Recording an admin audit"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<AdminAuditRecord>>> ListRecentAsync(
        int limit,
        CancellationToken cancellationToken = default
    )
    {
        if (limit <= 0)
        {
            return Result<ImmutableArray<AdminAuditRecord>>.Ok([]);
        }

        try
        {
            var entities = await _context
                .AdminAudit.AsNoTracking()
                .OrderByDescending(entry => entry.OccurredAt)
                .ThenByDescending(entry => entry.Id)
                .Take(limit)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var records = ImmutableArray.CreateBuilder<AdminAuditRecord>(entities.Count);
            foreach (var entity in entities)
            {
                try
                {
                    records.Add(
                        new AdminAuditRecord(
                            entity.Id,
                            entity.OccurredAt,
                            entity.Requester,
                            entity.RequesterAccountId,
                            entity.Role,
                            entity.Command,
                            entity.Target,
                            entity.Outcome,
                            entity.ErrorCode,
                            entity.RoleId,
                            entity.RoleName
                        )
                    );
                }
                catch (ArgumentException exception)
                {
                    return Result<ImmutableArray<AdminAuditRecord>>.Fail(
                        PersistenceErrors.InvalidStateError(
                            $"Admin audit {entity.Id} violates a durable invariant: {exception.Message}"
                        )
                    );
                }
            }

            return Result<ImmutableArray<AdminAuditRecord>>.Ok(records.ToImmutable());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<AdminAuditRecord>>.Fail(StorageErrors.Map(exception, "Listing admin audits"));
        }
    }
}
