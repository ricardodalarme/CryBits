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
