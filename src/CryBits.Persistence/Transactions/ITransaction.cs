using CryBits.Core.Results;

namespace CryBits.Persistence.Transactions;

/// <summary>
/// An open database transaction whose completion is explicit.
/// </summary>
/// <remarks>
/// <para>
/// The transaction is provider-owned and shares the provider scope with the unit of work and its
/// repositories. Dispose without committing rolls back, so an exception or an abandoned scope never
/// leaves an open transaction. Cancellation is passed to the provider; a cancelled commit is an
/// expected <see cref="Result"/> failure, not an exception used for control flow.
/// </para>
/// <para>
/// Nested transactions are unsupported. Committing or rolling back an already completed transaction is
/// <c>persistence.invalid_state</c>.
/// </para>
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
