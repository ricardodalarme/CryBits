using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Accounts;

namespace CryBits.Server.Moderation;

/// <summary>Persistent ban checks and mutations owned by the server.</summary>
public interface IBanService : ISessionBans
{
    // The three checks are declared again, so callers here do not depend on the session interface.
    /// <summary>Returns whether a peer address is banned.</summary>
    /// <param name="address">The peer address, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// <see langword="true"/> when banned or when storage cannot prove the subject is not banned.
    /// </returns>
    new Task<bool> IsAddressBannedAsync(string? address, CancellationToken cancellationToken = default);

    /// <summary>Returns whether an account is banned.</summary>
    /// <param name="accountId">The account identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// <see langword="true"/> when banned or when storage cannot prove the subject is not banned.
    /// </returns>
    new Task<bool> IsAccountBannedAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>Returns whether a character is banned.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// <see langword="true"/> when banned or when storage cannot prove the subject is not banned.
    /// </returns>
    new Task<bool> IsCharacterBannedAsync(Guid characterId, CancellationToken cancellationToken = default);

    /// <summary>Stores a ban, keeping an existing ban for the same subject.</summary>
    /// <param name="kind">The ban kind.</param>
    /// <param name="target">The normalized subject key.</param>
    /// <param name="reason">The optional reason.</param>
    /// <param name="bannedBy">Who issued the ban.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The stored ban, or a stable failure.</returns>
    Task<Result<BanRecord>> BanAsync(
        BanKind kind,
        string target,
        string? reason,
        string bannedBy,
        CancellationToken cancellationToken = default
    );

    /// <summary>Stores a ban that ends at <paramref name="expiresAt"/>, keeping an existing active ban.</summary>
    /// <param name="kind">The ban kind.</param>
    /// <param name="target">The normalized subject key.</param>
    /// <param name="reason">The optional reason.</param>
    /// <param name="bannedBy">Who issued the ban.</param>
    /// <param name="expiresAt">When the ban ends, or <see langword="null"/> for a permanent ban.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The stored ban, or a stable failure.</returns>
    Task<Result<BanRecord>> BanUntilAsync(
        BanKind kind,
        string target,
        string? reason,
        string bannedBy,
        DateTimeOffset? expiresAt,
        CancellationToken cancellationToken = default
    )
    {
        return BanAsync(kind, target, reason, bannedBy, cancellationToken);
    }

    /// <summary>Removes a ban.</summary>
    /// <param name="kind">The ban kind.</param>
    /// <param name="target">The normalized subject key.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or a stable failure when no ban existed.</returns>
    Task<Result> UnbanAsync(BanKind kind, string target, CancellationToken cancellationToken = default);

    /// <summary>Lists every stored ban.</summary>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The bans.</returns>
    Task<Result<IReadOnlyList<BanRecord>>> ListAsync(CancellationToken cancellationToken = default);
}
