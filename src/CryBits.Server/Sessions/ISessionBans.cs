namespace CryBits.Server.Sessions;

/// <summary>Whether someone who is connecting is banned. A check that cannot be proven answers that it is.</summary>
public interface ISessionBans
{
    /// <summary>Returns whether a peer address is banned.</summary>
    /// <param name="address">The peer address, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns><see langword="true"/> when banned.</returns>
    Task<bool> IsAddressBannedAsync(string? address, CancellationToken cancellationToken = default);

    /// <summary>Returns whether an account is banned.</summary>
    /// <param name="accountId">The account identity.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns><see langword="true"/> when banned.</returns>
    Task<bool> IsAccountBannedAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>Returns whether a character is banned.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns><see langword="true"/> when banned.</returns>
    Task<bool> IsCharacterBannedAsync(Guid characterId, CancellationToken cancellationToken = default);
}
