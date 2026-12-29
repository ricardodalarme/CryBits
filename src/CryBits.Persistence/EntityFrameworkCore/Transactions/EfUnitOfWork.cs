using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Infrastructure;
using CryBits.Persistence.Records;
using CryBits.Persistence.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CryBits.Persistence.EntityFrameworkCore.Transactions;

/// <summary>
/// The EF Core implementation of <see cref="IUnitOfWork"/>.
/// </summary>
/// <remarks>
/// <para>
/// The unit of work, the repositories built over the same context, and an open transaction share one
/// provider scope. A second transaction request is rejected instead of silently nesting, and
/// <see cref="SaveChangesAsync"/> flushes staged changes without committing the open transaction.
/// </para>
/// <para>
/// The W6-A repository contracts execute each call immediately: a repository write runs its version
/// guarded <c>UPDATE</c>/<c>DELETE</c> (or an internal <c>SaveChanges</c>) against this context before it
/// returns. <see cref="SaveChangesAsync"/> therefore only flushes changes a caller staged through this
/// unit of work's context; for a repository-only call it is a successful no-op. Atomicity across two
/// repositories is never implied by calling <see cref="SaveChangesAsync"/>: the caller must open
/// <see cref="BeginTransactionAsync"/> first. In particular W7-H must open an explicit transaction
/// around a trade's inventory transfer and its outbox row, and commit it, or the two writes are not
/// atomic.
/// </para>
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
    public async Task<Result<ITransaction>> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is not null || _context.Database.CurrentTransaction is not null)
        {
            return Result<ITransaction>.Fail(
                PersistenceErrors.InvalidStateError(
                    "A transaction is already open on this unit of work; nesting is unsupported."
                )
            );
        }

        try
        {
            var transaction = await _context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            _transaction = transaction;
            return Result<ITransaction>.Ok(new EfTransaction(transaction, Completed));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result<ITransaction>.Fail(StorageErrors.Map(exception, "Beginning a transaction"));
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
                    $"A staged optimistic update lost to a newer stored version: {exception.Message}"
                )
            );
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
