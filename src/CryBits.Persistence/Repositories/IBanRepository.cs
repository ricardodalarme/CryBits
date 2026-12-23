using CryBits.Core.Results;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.Repositories;

/// <summary>Durable access to persistent bans.</summary>
/// <remarks>
/// Lookups are by the ban kind and normalized target. Bans survive a restart and are enforced by the
/// authentication and character-selection paths; removals are explicit unban operations.
/// </remarks>
public interface IBanRepository
{
    /// <summary>Reads one ban by its subject.</summary>
    /// <param name="kind">The ban kind.</param>
    /// <param name="target">The normalized subject key.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The ban, or <c>persistence.not_found</c>.</returns>
    Task<Result<BanRecord>> GetAsync(
        BanKind kind,
        string target,
        CancellationToken cancellationToken = default);

    /// <summary>Creates a ban.</summary>
    /// <param name="ban">The ban to store.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The stored ban, or <c>persistence.duplicate</c> when the subject is already banned.</returns>
    Task<Result<BanRecord>> CreateAsync(
        BanRecord ban,
        CancellationToken cancellationToken = default);

    /// <summary>Removes a ban.</summary>
    /// <param name="kind">The ban kind.</param>
    /// <param name="target">The normalized subject key.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or <c>persistence.not_found</c> when no ban exists.</returns>
    Task<Result> DeleteAsync(
        BanKind kind,
        string target,
        CancellationToken cancellationToken = default);

    /// <summary>Lists every stored ban in deterministic order.</summary>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The bans ordered by kind then target.</returns>
    Task<Result<System.Collections.Immutable.ImmutableArray<BanRecord>>> ListAsync(
        CancellationToken cancellationToken = default);
}
