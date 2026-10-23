using CryBits.Core.Results;

namespace CryBits.Persistence.Transactions;

/// <summary>
/// An open database transaction whose completion is explicit.
/// </summary>
/// <remarks>
/// The transaction is provider-owned. Dispose without committing rolls back, so an exception or an
/// abandoned scope never leaves an open transaction. Cancellation is passed to the provider; a
/// cancelled commit is an expected <see cref="Result"/> failure, not an exception used for control flow.
/// </remarks>
public interface ITransaction : IAsyncDisposable
{
    /// <summary>Commits the transaction.</summary>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or a stable persistence failure when the commit cannot complete.</returns>
    Task<Result> CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>Rolls the transaction back.</summary>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or a stable persistence failure when the rollback cannot complete.</returns>
    Task<Result> RollbackAsync(CancellationToken cancellationToken = default);
}
