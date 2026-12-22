using CryBits.Core.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CryBits.Persistence.EntityFrameworkCore.Infrastructure;

/// <summary>
/// Runs a multi-statement repository operation as one atomic unit.
/// </summary>
/// <remarks>
/// <para>
/// When the repository owns the scope it opens a transaction and commits or rolls back with the result.
/// When the caller already opened a transaction (a trade commit, a content promotion batch) the
/// operation runs inside a savepoint, so a failed guard or a storage exception undoes only this
/// operation's writes instead of leaving a half-applied change in the caller's transaction.
/// </para>
/// <para>
/// A repository method therefore never writes a membership row, an archive, or a version advance that
/// survives a later failure in the same unit of work.
/// </para>
/// </remarks>
internal static class AtomicScope
{
    /// <summary>The savepoint every nested operation rolls back to.</summary>
    private const string SavepointName = "crybits_atomic";

    /// <summary>Runs an operation atomically.</summary>
    /// <typeparam name="T">The success value.</typeparam>
    /// <param name="context">The context that owns the connection.</param>
    /// <param name="action">The operation to run.</param>
    /// <param name="cancellationToken">Cancels the database calls.</param>
    /// <returns>The operation's result.</returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public static async Task<Result<T>> RunAsync<T>(
        CryBitsDbContext context,
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(action);

        if (context.Database.CurrentTransaction is { } ambient)
        {
            return await RunInAmbientTransactionAsync(ambient, action, cancellationToken)
                .ConfigureAwait(false);
        }

        await using var transaction = await context.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        var result = await action(cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return result;
    }

    private static async Task<Result<T>> RunInAmbientTransactionAsync<T>(
        IDbContextTransaction ambient,
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken cancellationToken)
    {
        await ambient.CreateSavepointAsync(SavepointName, cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await action(cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                await ambient
                    .ReleaseSavepointAsync(SavepointName, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await ambient
                    .RollbackToSavepointAsync(SavepointName, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            return result;
        }
        catch
        {
            await TryRollbackToSavepointAsync(ambient).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task TryRollbackToSavepointAsync(IDbContextTransaction ambient)
    {
        try
        {
            await ambient
                .RollbackToSavepointAsync(SavepointName, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (
            StorageErrors.IsStorageFailure(exception) || exception is InvalidOperationException)
        {
            // The original failure is the one the caller must see; a cleanup failure cannot mask it.
        }
    }
}
