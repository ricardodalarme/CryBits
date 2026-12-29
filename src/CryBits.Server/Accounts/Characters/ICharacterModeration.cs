namespace CryBits.Server.Accounts.Characters;

/// <summary>Records which account a selected character belongs to so its stored mute applies.</summary>
public interface ICharacterModeration
{
    /// <summary>Records which account a selected character belongs to and the mute stored on it.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <param name="accountId">The owning account.</param>
    /// <param name="storedMute">
    /// Whether the stored account is muted. <see langword="false"/> never lifts a mute, so a read that
    /// raced a new mute cannot undo it.
    /// </param>
    /// <param name="mutedUntil">When the stored mute ends, or <see langword="null"/> for a permanent mute.</param>
    void Track(Guid characterId, Guid accountId, bool storedMute, DateTimeOffset? mutedUntil = null);
}
