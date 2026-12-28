using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;

namespace CryBits.Server.Zones;

/// <summary>
/// What the zones ask and tell about the players behind their characters. Tick thread only.
/// </summary>
internal interface IZonePlayers
{
    /// <summary>Whether the session still exists, in any state.</summary>
    bool Exists(SessionId session);

    /// <summary>Whether the player is still there: the session exists, is connected and is not ending.</summary>
    bool IsConnected(SessionId session);

    /// <summary>Whether the session is about to be aborted.</summary>
    bool IsAborting(SessionId session);

    /// <summary>Whether the player is waiting to enter a zone.</summary>
    bool IsEntering(SessionId session);

    /// <summary>Whether the session is playing this character of this account.</summary>
    bool IsPlaying(SessionId session, Guid accountId, Guid characterId);

    /// <summary>Adds where every character the account is playing right now stands.</summary>
    void CollectPlaying(Guid accountId, List<(ZoneId Zone, EntityHandle Handle)> into);

    /// <summary>
    /// Adds every player who is neither gone nor aborting, in ascending session order, with the zone they watch.
    /// </summary>
    void CollectRemaining(List<(SessionId Session, ZoneId Watching)> into);

    /// <summary>Delivers a spawned character; <see langword="false"/> when the session cannot take it.</summary>
    bool TryDeliverSpawn(SessionId session, ZoneId zone, EntityHandle handle, EntityKey key);

    /// <summary>Delivers a failed spawn; <see langword="false"/> when the session cannot take it.</summary>
    bool TryDeliverSpawnFailure(SessionId session, ZoneId zone, string code, string detail);

    /// <summary>Makes the player watch the zone their character moved to.</summary>
    void EnterZone(SessionId session, ZoneId zone);

    /// <summary>Disconnects a player because of a server error.</summary>
    void Abort(SessionId session);
}
