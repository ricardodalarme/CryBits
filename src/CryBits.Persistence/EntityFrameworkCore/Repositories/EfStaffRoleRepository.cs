using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.EntityFrameworkCore.Infrastructure;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>The EF Core implementation of <see cref="IStaffRoleRepository"/>.</summary>
public sealed class EfStaffRoleRepository : IStaffRoleRepository
{
    private readonly CryBitsDbContext _context;

    /// <summary>Creates the repository over a provider scope.</summary>
    /// <param name="context">The context owned by the same unit of work.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfStaffRoleRepository(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Result<StaffRoleAssignmentRecord>> GetAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var entity = await _context
                .StaffRoleAssignments.AsNoTracking()
                .SingleOrDefaultAsync(assignment => assignment.AccountId == accountId, cancellationToken)
                .ConfigureAwait(false);
            return entity is null
                ? Result<StaffRoleAssignmentRecord>.Fail(
                    PersistenceErrors.NotFoundError($"Account {accountId} holds no staff role.")
                )
                : Map(entity);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<StaffRoleAssignmentRecord>.Fail(
                StorageErrors.Map(exception, "Reading a staff role assignment")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<StaffRoleAssignmentRecord>>> ListAsync(
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var entities = await _context
                .StaffRoleAssignments.AsNoTracking()
                .OrderBy(assignment => assignment.AccountId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var records = ImmutableArray.CreateBuilder<StaffRoleAssignmentRecord>(entities.Count);
            foreach (var entity in entities)
            {
                var mapped = Map(entity);
                if (mapped.IsFailure)
                {
                    return Result<ImmutableArray<StaffRoleAssignmentRecord>>.Fail(mapped.Error);
                }

                records.Add(mapped.Value);
            }

            return Result<ImmutableArray<StaffRoleAssignmentRecord>>.Ok(records.MoveToImmutable());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<StaffRoleAssignmentRecord>>.Fail(
                StorageErrors.Map(exception, "Listing staff role assignments")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<StaffRoleAssignmentRecord>> AssignAsync(
        StaffRoleAssignmentRecord assignment,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(assignment);
        try
        {
            var affected = await _context
                .StaffRoleAssignments.Where(stored => stored.AccountId == assignment.AccountId)
                .ExecuteUpdateAsync(
                    setters =>
                        setters
                            .SetProperty(stored => stored.RoleId, assignment.RoleId)
                            .SetProperty(stored => stored.AssignedBy, assignment.AssignedBy)
                            .SetProperty(stored => stored.AssignedAt, assignment.AssignedAt.ToUniversalTime()),
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (affected == 0)
            {
                var entity = ToEntity(assignment);
                _context.StaffRoleAssignments.Add(entity);
                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                _context.Entry(entity).State = EntityState.Detached;
            }

            return Map(ToEntity(assignment));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<StaffRoleAssignmentRecord>.Fail(StorageErrors.Map(exception, "Assigning a staff role"));
        }
    }

    /// <inheritdoc />
    public async Task<Result> RevokeAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        try
        {
            var affected = await _context
                .StaffRoleAssignments.Where(stored => stored.AccountId == accountId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
            return affected > 0
                ? Result.Ok()
                : Result.Fail(PersistenceErrors.NotFoundError($"Account {accountId} holds no staff role."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(StorageErrors.Map(exception, "Revoking a staff role"));
        }
    }

    private static Result<StaffRoleAssignmentRecord> Map(StaffRoleAssignmentEntity entity)
    {
        try
        {
            return Result<StaffRoleAssignmentRecord>.Ok(
                new StaffRoleAssignmentRecord(entity.AccountId, entity.RoleId, entity.AssignedBy, entity.AssignedAt)
            );
        }
        catch (ArgumentException exception)
        {
            return Result<StaffRoleAssignmentRecord>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"Staff role assignment for account {entity.AccountId} violates a durable invariant: {exception.Message}"
                )
            );
        }
    }

    private static StaffRoleAssignmentEntity ToEntity(StaffRoleAssignmentRecord record) =>
        new()
        {
            AccountId = record.AccountId,
            RoleId = record.RoleId,
            AssignedBy = record.AssignedBy,
            AssignedAt = record.AssignedAt.ToUniversalTime(),
        };
}
