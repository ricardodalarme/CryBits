using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Chat;
using CryBits.Server.Accounts;
using System.Collections.Concurrent;

namespace CryBits.Server.Admin;

/// <summary>
/// The in-memory view of account mutes that the chat system reads on the tick thread.
/// </summary>
/// <remarks>
/// A mute belongs to an account and is stored on it (<see cref="AccountStatusPolicy.Muted"/>), so it
/// covers every character of the account and survives a restart. The cache answers
/// <see cref="IChatModerationQuery.IsSilenced"/> without I/O or allocation: selecting a character records
/// which account owns it, and <see cref="AdminService"/> mutes accounts off the tick.
/// </remarks>
public sealed class ModerationCache : IChatModerationQuery
{
    private readonly ConcurrentDictionary<Guid, Guid> _owners = new();
    private readonly ConcurrentDictionary<Guid, byte> _muted = new();

    /// <summary>Records which account a selected character belongs to and the mute stored on it.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <param name="accountId">The owning account.</param>
    /// <param name="storedMute">
    /// Whether the stored account is muted. <see langword="false"/> never lifts a mute, so a read that
    /// raced a new mute cannot undo it.
    /// </param>
    public void Track(Guid characterId, Guid accountId, bool storedMute)
    {
        _owners[characterId] = accountId;
        if (storedMute)
        {
            Mute(accountId);
        }
    }

    /// <summary>Mutes one account.</summary>
    /// <param name="accountId">The account.</param>
    public void Mute(Guid accountId)
    {
        if (accountId != Guid.Empty)
        {
            _muted[accountId] = 0;
        }
    }

    /// <summary>Removes an account's mute.</summary>
    /// <param name="accountId">The account.</param>
    /// <returns><see langword="true"/> when the account was muted.</returns>
    public bool Unmute(Guid accountId) => _muted.TryRemove(accountId, out _);

    /// <summary>Returns whether an account is muted.</summary>
    /// <param name="accountId">The account.</param>
    /// <returns><see langword="true"/> when muted.</returns>
    public bool IsMuted(Guid accountId) => _muted.ContainsKey(accountId);

    /// <inheritdoc />
    public bool IsSilenced(EntityKey sender) =>
        _owners.TryGetValue(sender.Value, out var accountId) && IsMuted(accountId);
}
