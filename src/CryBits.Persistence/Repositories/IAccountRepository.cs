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
/// Expected failures are result values with stable <see cref="PersistenceErrors"/> codes. A duplicate
/// <see cref="AccountRecord.UsernameNormalized"/> yields <c>persistence.duplicate</c>.
/// </para>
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

    /// <summary>Updates an existing account.</summary>
    /// <param name="account">The full account to store.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The stored account, <c>persistence.not_found</c> when it does not exist, or
    /// <c>persistence.duplicate</c> when another account already holds the normalized username.
    /// </returns>
    Task<Result<AccountRecord>> UpdateAsync(
        AccountRecord account,
        CancellationToken cancellationToken = default);
}
