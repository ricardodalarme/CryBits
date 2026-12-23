using CryBits.Core.Results;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.Repositories;

/// <summary>
/// Durable access to account records.
/// </summary>
/// <remarks>
/// <para>
/// Every member is asynchronous and cancellation-aware. Account work belongs to the authentication and
/// persistence workers; no member may be called on the simulation tick thread.
/// </para>
/// <para>
/// Expected failures are result values with stable <see cref="PersistenceErrors"/> codes. Updates are
/// optimistic: the caller cites the <see cref="AccountRecord.Version"/> it read and the repository
/// stores <c>Version + 1</c>. A record whose version differs from <c>expectedVersion</c>
/// is rejected with <c>persistence.invalid_state</c> instead of being written under the wrong token.
/// </para>
/// <para>Failure matrix:</para>
/// <list type="bullet">
///   <item><description><c>persistence.not_found</c>: lookup or update of a missing account.</description></item>
///   <item><description><c>persistence.conflict</c>: update cites a stale <c>expectedVersion</c>.</description></item>
///   <item><description><c>persistence.duplicate</c>: create or rename collides on the normalized username.</description></item>
///   <item><description><c>persistence.invalid_state</c>: the record version disagrees with the expected version.</description></item>
///   <item><description><c>persistence.unavailable</c>: storage cannot be reached.</description></item>
///   <item><description><see cref="OperationCanceledException"/>: the supplied token is cancelled before the call completes.</description></item>
/// </list>
/// </remarks>
public interface IAccountRepository
{
    /// <summary>Finds an account by its normalized username.</summary>
    /// <param name="usernameNormalized">The unique normalized username.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The account, or <c>persistence.not_found</c>.</returns>
    Task<Result<AccountRecord>> FindByNormalizedUsernameAsync(
        string usernameNormalized,
        CancellationToken cancellationToken = default);

    /// <summary>Reads an account by identity.</summary>
    /// <param name="accountId">The account identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The account, or <c>persistence.not_found</c>.</returns>
    Task<Result<AccountRecord>> GetAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    /// <summary>Creates an account.</summary>
    /// <param name="account">The account to create.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The stored account, or <c>persistence.duplicate</c> when the normalized username already exists.
    /// </returns>
    Task<Result<AccountRecord>> CreateAsync(
        AccountRecord account,
        CancellationToken cancellationToken = default);

    /// <summary>Updates an existing account at the next optimistic version.</summary>
    /// <param name="account">The full account to store. Its <see cref="AccountRecord.Version"/> must equal <c>expectedVersion</c>.</param>
    /// <param name="expectedVersion">The version the caller read.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The stored account with <see cref="AccountRecord.Version"/> incremented,
    /// <c>persistence.not_found</c> when it does not exist, <c>persistence.conflict</c> when the stored
    /// version differs from <c>expectedVersion</c>, <c>persistence.invalid_state</c> when
    /// the record version is inconsistent, or <c>persistence.duplicate</c> when another account
    /// already holds the normalized username.
    /// </returns>
    Task<Result<AccountRecord>> UpdateAsync(
        AccountRecord account,
        long expectedVersion,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an account and all data it owns in one transaction at the expected optimistic version.
    /// </summary>
    /// <param name="accountId">The account identity.</param>
    /// <param name="expectedVersion">The version the caller read before verifying the credential.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// Success, <c>persistence.not_found</c> when the account does not exist, or
    /// <c>persistence.conflict</c> when the stored version differs from <paramref name="expectedVersion"/>.
    /// </returns>
    /// <remarks>
    /// The account's characters, their party memberships, and any party they lead are removed together
    /// with the account row, so a deletion cannot leave orphaned characters or rows that reference them.
    /// The version guard makes the check-then-delete atomic with respect to another writer that changed
    /// the account after the caller verified its password or reset token.
    /// </remarks>
    Task<Result> DeleteAsync(
        Guid accountId,
        long expectedVersion,
        CancellationToken cancellationToken = default);
}
