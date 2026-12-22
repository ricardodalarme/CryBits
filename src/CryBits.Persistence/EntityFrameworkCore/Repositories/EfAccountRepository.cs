using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.EntityFrameworkCore.Mapping;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>
/// The EF Core implementation of <see cref="IAccountRepository"/>.
/// </summary>
/// <remarks>
/// Reads are untracked. Updates are a single version-guarded <c>UPDATE</c> statement, so two writers
/// cannot both advance the same version: the loser sees zero affected rows and receives
/// <c>persistence.conflict</c>.
/// </remarks>
public sealed class EfAccountRepository : IAccountRepository
{
    private readonly CryBitsDbContext _context;

    /// <summary>Creates the repository over a provider scope.</summary>
    /// <param name="context">The context owned by the same unit of work.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfAccountRepository(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Result<AccountRecord>> FindByNormalizedUsernameAsync(
        string usernameNormalized,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = await _context.Accounts
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    account => account.UsernameNormalized == usernameNormalized,
                    cancellationToken)
                .ConfigureAwait(false);

            return entity is null
                ? Result<AccountRecord>.Fail(
                    PersistenceErrors.NotFoundError(
                        $"No account has the normalized username '{usernameNormalized}'."))
                : Map(entity);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<AccountRecord>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Reading an account by username"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<AccountRecord>> GetAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = await _context.Accounts
                .AsNoTracking()
                .SingleOrDefaultAsync(account => account.Id == accountId, cancellationToken)
                .ConfigureAwait(false);

            return entity is null
                ? Result<AccountRecord>.Fail(
                    PersistenceErrors.NotFoundError($"Account {accountId} does not exist."))
                : Map(entity);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<AccountRecord>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Reading an account"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<AccountRecord>> CreateAsync(
        AccountRecord account,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        var entity = RecordMapping.ToEntity(account);
        try
        {
            _context.Accounts.Add(entity);
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _context.Entry(entity).State = EntityState.Detached;
            return Map(entity);
        }
        catch (OperationCanceledException)
        {
            _context.Entry(entity).State = EntityState.Detached;
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            _context.Entry(entity).State = EntityState.Detached;
            return Result<AccountRecord>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Creating an account"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<AccountRecord>> UpdateAsync(
        AccountRecord account,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        if (expectedVersion < 0 || account.Version != expectedVersion)
        {
            return Result<AccountRecord>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"Account {account.Id} carries version {account.Version} but the update expected {expectedVersion}."));
        }

        try
        {
            var affected = await _context.Accounts
                .Where(stored => stored.Id == account.Id && stored.Version == expectedVersion)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(stored => stored.UsernameNormalized, account.UsernameNormalized)
                        .SetProperty(stored => stored.UsernameDisplay, account.UsernameDisplay)
                        .SetProperty(stored => stored.PasswordHash, account.PasswordHash)
                        .SetProperty(stored => stored.PasswordScheme, account.PasswordScheme)
                        .SetProperty(stored => stored.Access, account.Access)
                        .SetProperty(stored => stored.Status, account.Status)
                        .SetProperty(stored => stored.RecoveryCodeHash, account.RecoveryCodeHash)
                        .SetProperty(stored => stored.RecoveryCodeScheme, account.RecoveryCodeScheme)
                        .SetProperty(stored => stored.UpdatedAt, account.UpdatedAt.ToUniversalTime())
                        .SetProperty(stored => stored.Version, expectedVersion + 1),
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected == 0)
            {
                return await MissingOrConflictAsync(account.Id, cancellationToken).ConfigureAwait(false);
            }

            var stored = await _context.Accounts
                .AsNoTracking()
                .SingleAsync(value => value.Id == account.Id, cancellationToken)
                .ConfigureAwait(false);
            return Map(stored);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<AccountRecord>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Updating an account"));
        }
    }

    private static Result<AccountRecord> Map(AccountEntity entity)
    {
        try
        {
            return Result<AccountRecord>.Ok(RecordMapping.ToRecord(entity));
        }
        catch (ArgumentException exception)
        {
            return Result<AccountRecord>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"Account {entity.Id} violates a durable invariant: {exception.Message}"));
        }
    }

    private async Task<Result<AccountRecord>> MissingOrConflictAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var exists = await _context.Accounts
            .AsNoTracking()
            .AnyAsync(account => account.Id == accountId, cancellationToken)
            .ConfigureAwait(false);

        return Result<AccountRecord>.Fail(
            exists
                ? PersistenceErrors.ConflictError(
                    $"Account {accountId} was changed by another writer; reload it and retry.")
                : PersistenceErrors.NotFoundError($"Account {accountId} does not exist."));
    }
}
