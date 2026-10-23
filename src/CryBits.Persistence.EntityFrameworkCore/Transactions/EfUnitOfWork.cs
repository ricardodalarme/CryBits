using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Infrastructure;
using CryBits.Persistence.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CryBits.Persistence.EntityFrameworkCore.Transactions;

/// <summary>
/// The EF Core implementation of <see cref="IUnitOfWork"/>.
/// </summary>
/// <remarks>
/// The unit of work, the repositories built over the same context, and an open transaction share one
/// provider scope. A second transaction request is rejected instead of silently nesting, and
/// <see cref="SaveChangesAsync"/> flushes staged changes without committing the open transaction.
/// </remarks>
public sealed class EfUnitOfWork : IUnitOfWork
{
    private readonly CryBitsDbContext _context;
    private IDbContextTransaction? _transaction;

    /// <summary>Creates the unit of work over a provider scope.</summary>
    /// <param name="context">The context shared with the repositories.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfUnitOfWork(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Result<ITransaction>> BeginTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        if (_transaction is not null || _context.Database.CurrentTransaction is not null)
        {
            return Result<ITransaction>.Fail(
                PersistenceErrors.InvalidStateError(
                    "A transaction is already open on this unit of work; nesting is unsupported."));
        }

        try
        {
            var transaction = await _context.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);
            _transaction = transaction;
            return Result<ITransaction>.Ok(new EfTransaction(transaction, Completed));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ITransaction>.Fail(
                StorageErrors.Map(exception, "Beginning a transaction"));
        }
    }

    /// <inheritdoc />
    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            return Result.Fail(
                PersistenceErrors.ConflictError(
                    $"A staged optimistic update lost to a newer stored version: {exception.Message}"));
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(StorageErrors.Map(exception, "Saving staged changes"));
        }
    }

    private void Completed()
    {
        _transaction = null;
    }
}
