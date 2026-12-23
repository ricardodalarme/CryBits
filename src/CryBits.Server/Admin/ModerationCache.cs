using System.Collections.Concurrent;
using CryBits.Core.Ids;
using CryBits.Simulation.Systems.Chat;

namespace CryBits.Server.Admin;

/// <summary>
/// The in-memory mute session state the chat system reads on the tick thread.
/// </summary>
/// <remarks>
/// The cache answers <see cref="IChatModerationQuery.IsSilenced"/> without I/O or allocation. Mutes are
/// keyed by the durable character identity (which is also the character's entity key), and are applied by
/// <see cref="AdminService"/> off the tick. They last until unmuted or the server restarts.
/// </remarks>
public sealed class ModerationCache : IChatModerationQuery
{
    private readonly ConcurrentDictionary<Guid, byte> _muted = new();

    /// <summary>Mutes one character.</summary>
    /// <param name="characterId">The durable character identity.</param>
    public void Mute(Guid characterId)
    {
        if (characterId != Guid.Empty)
        {
            _muted[characterId] = 0;
        }
    }

    /// <summary>Removes a character's mute.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <returns><see langword="true"/> when the character was muted.</returns>
    public bool Unmute(Guid characterId) =>
        characterId != Guid.Empty && _muted.TryRemove(characterId, out _);

    /// <summary>Returns whether a character is muted.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <returns><see langword="true"/> when muted.</returns>
    public bool IsMuted(Guid characterId) =>
        characterId != Guid.Empty && _muted.ContainsKey(characterId);

    /// <inheritdoc />
    public bool IsSilenced(EntityKey sender) => !sender.IsEmpty && _muted.ContainsKey(sender.Value);
}
