using CryBits.Core.Results;

namespace CryBits.Persistence.Transactions;

/// <summary>
/// The unit-of-work seam between the server and a database provider.
/// </summary>
/// <remarks>
/// <para>
/// Repositories stage changes; <see cref="SaveChangesAsync"/> makes them durable. A caller that needs
/// several records to change atomically opens a transaction, performs the writes, and commits, so a
/// critical change (for example a trade commit with its outbox message) is all-or-nothing.
/// </para>
/// <para>
/// Every member is asynchronous and cancellation-aware. The unit of work belongs to the persistence
/// worker; it must never be awaited on the simulation tick thread.
/// </para>
/// <para>
/// The unit of work, its repositories, and its open transaction share one provider scope. Nested
/// transactions are unsupported: a second <see cref="BeginTransactionAsync"/> while one is open is
/// <c>persistence.invalid_state</c>. <see cref="SaveChangesAsync"/> flushes staged changes into that
/// scope but does not commit an open transaction; only <see cref="ITransaction.CommitAsync"/> makes
/// them durable. Disposing an uncommitted transaction rolls it back.
/// </para>
/// <para>Failure matrix:</para>
/// <list type="bullet">
///   <item><description><c>persistence.invalid_state</c>: a nested transaction is requested or the scope is already completed.</description></item>
///   <item><description><c>persistence.conflict</c>: a staged optimistic update lost to a newer stored version.</description></item>
///   <item><description><c>persistence.unavailable</c>: the provider cannot be reached.</description></item>
///   <item><description><see cref="OperationCanceledException"/>: the supplied token is cancelled before the call completes.</description></item>
/// </list>
/// </remarks>
public interface IUnitOfWork
{
    /// <summary>Begins a transaction.</summary>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The open transaction, or a stable persistence failure.</returns>
    Task<Result<ITransaction>> BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>Flushes staged changes to durable storage.</summary>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or a stable persistence failure such as <c>persistence.conflict</c>.</returns>
    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}
