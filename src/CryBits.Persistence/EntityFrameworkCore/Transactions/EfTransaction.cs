using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Infrastructure;
using CryBits.Persistence.Transactions;
using Microsoft.EntityFrameworkCore.Storage;

namespace CryBits.Persistence.EntityFrameworkCore.Transactions;

/// <summary>
/// The EF Core implementation of <see cref="ITransaction"/>.
/// </summary>
/// <remarks>
/// Disposing without a commit rolls back, so an exception or an abandoned scope never leaves an open
/// transaction behind. Completing twice is <c>persistence.invalid_state</c>.
/// </remarks>
internal sealed class EfTransaction : ITransaction
{
    private readonly IDbContextTransaction _transaction;
    private readonly Action _completed;
    private bool _isComplete;

    /// <summary>Creates the transaction over a provider transaction.</summary>
    /// <param name="transaction">The provider transaction.</param>
    /// <param name="completed">Releases the owning unit of work when the transaction completes.</param>
    public EfTransaction(IDbContextTransaction transaction, Action completed)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(completed);
        _transaction = transaction;
        _completed = completed;
    }

    /// <inheritdoc />
    public async Task<Result> CommitAsync(CancellationToken cancellationToken = default)
    {
        if (_isComplete)
        {
            return Result.Fail(
                PersistenceErrors.InvalidStateError("The transaction is already complete."));
        }

        try
        {
            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return Result.Ok();
        }
        catch (OperationCanceledException)
        {
            return Result.Fail(
                PersistenceErrors.UnavailableError("The transaction commit was cancelled."));
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(StorageErrors.Map(exception, "Committing a transaction"));
        }
        finally
        {
            _isComplete = true;
            _completed();
        }
    }

    /// <inheritdoc />
    public async Task<Result> RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_isComplete)
        {
            return Result.Fail(
                PersistenceErrors.InvalidStateError("The transaction is already complete."));
        }

        try
        {
            await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return Result.Ok();
        }
        catch (OperationCanceledException)
        {
            return Result.Fail(
                PersistenceErrors.UnavailableError("The transaction rollback was cancelled."));
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(StorageErrors.Map(exception, "Rolling back a transaction"));
        }
        finally
        {
            _isComplete = true;
            _completed();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (!_isComplete)
        {
            try
            {
                await _transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
            {
                // Disposal after a failed write cannot recover; the transaction is discarded anyway.
            }
            finally
            {
                _isComplete = true;
                _completed();
            }
        }

        await _transaction.DisposeAsync().ConfigureAwait(false);
    }
}
