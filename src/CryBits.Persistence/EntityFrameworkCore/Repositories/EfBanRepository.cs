using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.EntityFrameworkCore.Infrastructure;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>The EF Core implementation of <see cref="IBanRepository"/>.</summary>
public sealed class EfBanRepository : IBanRepository
{
    private readonly CryBitsDbContext _context;

    /// <summary>Creates the repository over a provider scope.</summary>
    /// <param name="context">The context owned by the same unit of work.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfBanRepository(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Result<BanRecord>> GetAsync(
        BanKind kind,
        string target,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var normalized = Normalize(kind, target);
            var entity = await _context.Bans
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    ban => ban.Kind == (int)kind && ban.Target == normalized,
                    cancellationToken)
                .ConfigureAwait(false);

            return entity is null
                ? Result<BanRecord>.Fail(
                    PersistenceErrors.NotFoundError($"No {kind} ban exists for '{normalized}'."))
                : Map(entity);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<BanRecord>.Fail(StorageErrors.Map(exception, "Reading a ban"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<BanRecord>> CreateAsync(
        BanRecord ban,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ban);

        var entity = ToEntity(ban);
        try
        {
            _context.Bans.Add(entity);
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _context.Entry(entity).State = EntityState.Detached;
            return Map(entity);
        }
        catch (OperationCanceledException)
        {
            _context.Entry(entity).State = EntityState.Detached;
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            _context.Entry(entity).State = EntityState.Detached;
            return Result<BanRecord>.Fail(
                StorageErrors.Map(exception, "Creating a ban"));
        }
    }

    /// <inheritdoc />
    public async Task<Result> DeleteAsync(
        BanKind kind,
        string target,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var normalized = Normalize(kind, target);
            var affected = await _context.Bans
                .Where(ban => ban.Kind == (int)kind && ban.Target == normalized)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            return affected > 0
                ? Result.Ok()
                : Result.Fail(
                    PersistenceErrors.NotFoundError($"No {kind} ban exists for '{normalized}'."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(StorageErrors.Map(exception, "Deleting a ban"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<BanRecord>>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entities = await _context.Bans
                .AsNoTracking()
                .OrderBy(ban => ban.Kind)
                .ThenBy(ban => ban.Target)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var records = ImmutableArray.CreateBuilder<BanRecord>(entities.Count);
            foreach (var entity in entities)
            {
                var mapped = Map(entity);
                if (mapped.IsFailure)
                {
                    return Result<ImmutableArray<BanRecord>>.Fail(mapped.Error);
                }

                records.Add(mapped.Value);
            }

            return Result<ImmutableArray<BanRecord>>.Ok(records.MoveToImmutable());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<BanRecord>>.Fail(StorageErrors.Map(exception, "Listing bans"));
        }
    }

    private static string Normalize(BanKind kind, string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var trimmed = target.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("A ban target must not be blank.", nameof(target));
        }

        return kind == BanKind.Address
            ? trimmed.ToLowerInvariant()
            : trimmed;
    }

    private static BanEntity ToEntity(BanRecord ban) =>
        new()
        {
            Id = ban.Id,
            Kind = (int)ban.Kind,
            Target = Normalize(ban.Kind, ban.Target),
            Reason = ban.Reason,
            BannedBy = ban.BannedBy,
            CreatedAt = ban.CreatedAt.ToUniversalTime(),
            ExpiresAt = ban.ExpiresAt?.ToUniversalTime(),
        };

    private static Result<BanRecord> Map(BanEntity entity)
    {
        try
        {
            return Result<BanRecord>.Ok(
                new BanRecord(
                    entity.Id,
                    (BanKind)entity.Kind,
                    entity.Target,
                    entity.Reason,
                    entity.BannedBy,
                    entity.CreatedAt,
                    entity.ExpiresAt));
        }
        catch (Exception exception) when (exception is ArgumentException or ArgumentOutOfRangeException)
        {
            return Result<BanRecord>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"Ban {entity.Id} violates a durable invariant: {exception.Message}"));
        }
    }
}
