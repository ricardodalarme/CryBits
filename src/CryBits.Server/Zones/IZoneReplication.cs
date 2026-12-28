using CryBits.Content.Catalogs;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Zones;

/// <summary>
/// What the zones report to whoever shows the world to the players. Tick thread only.
/// </summary>
internal interface IZoneReplication
{
    /// <summary>A zone started running.</summary>
    void Open(ZoneState zone);

    /// <summary>A zone stopped running.</summary>
    void Close(ZoneId zone);

    /// <summary>A character moved to another zone, so its player starts over there.</summary>
    void Moved(SessionId session, ZoneId zone, EntityHandle who, Position at, Tick tick);

    /// <summary>Adds every session that is watching the world.</summary>
    void CollectWatchers(List<SessionId> into);

    /// <summary>Forgets what a session was watching; returns the character it watched with.</summary>
    bool TryForget(SessionId session, out EntityKey character);

    /// <summary>Releases what is left of a session's view.</summary>
    void Release(SessionId session);

    /// <summary>Drops every pending request for a fresh view.</summary>
    void DropKeyframeRequests();

    /// <summary>Tells a player their session is refused, and why.</summary>
    void Reject(SessionId session, ProtocolErrorCode code, string detail);

    /// <summary>Tells one player something, in the chat, in the game's language when the key is translated.</summary>
    void Notify(SessionId session, ContentSnapshot content, string key, string fallback);
}
