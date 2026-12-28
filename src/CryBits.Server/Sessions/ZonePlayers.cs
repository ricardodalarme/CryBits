using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Server.Zones;

namespace CryBits.Server.Sessions;

/// <summary>Answers the zones from the session actors.</summary>
internal sealed class ZonePlayers(ISessionManager sessions) : IZonePlayers
{
    public bool Exists(SessionId session) => sessions.TryGet(session, out _);

    public bool IsConnected(SessionId session) =>
        sessions.TryGet(session, out var actor)
        && !actor.HasDisconnected
        && actor.State is not (SessionState.Draining or SessionState.Closed);

    public bool IsAborting(SessionId session) =>
        sessions.TryGet(session, out var actor) && actor.AbortReason != SessionCloseReason.None;

    public bool IsEntering(SessionId session) =>
        sessions.TryGet(session, out var actor) && !actor.HasDisconnected && actor.State == SessionState.EnteringZone;

    public bool IsPlaying(SessionId session, Guid accountId, Guid characterId) =>
        sessions.TryGet(session, out var actor)
        && !actor.HasDisconnected
        && actor.State == SessionState.Active
        && actor.CharacterId == characterId
        && actor.AccountId == accountId;

    public void CollectPlaying(Guid accountId, List<(ZoneId Zone, EntityHandle Handle)> into)
    {
        foreach (var actor in sessions.Sessions)
        {
            if (
                actor.AccountId == accountId
                && !actor.HasDisconnected
                && actor.State == SessionState.Active
                && actor.SpawnHandle != EntityHandle.None
            )
            {
                into.Add((actor.Observer.Zone, actor.SpawnHandle));
            }
        }
    }

    public void CollectRemaining(List<(SessionId Session, ZoneId Watching)> into)
    {
        foreach (var actor in sessions.Sessions)
        {
            if (actor.AbortReason == SessionCloseReason.None && !actor.HasDisconnected)
            {
                into.Add((actor.Id, actor.Observer.Zone));
            }
        }

        into.Sort(static (left, right) => left.Session.Value.CompareTo(right.Session.Value));
    }

    public bool TryDeliverSpawn(SessionId session, ZoneId zone, EntityHandle handle, EntityKey key) =>
        sessions.TryGet(session, out var actor)
        && actor.TryEnqueue(new SessionMessage.CharacterSpawned(zone, handle, key));

    public bool TryDeliverSpawnFailure(SessionId session, ZoneId zone, string code, string detail) =>
        sessions.TryGet(session, out var actor)
        && actor.TryEnqueue(new SessionMessage.CharacterSpawnFailed(zone, code, detail));

    public void EnterZone(SessionId session, ZoneId zone)
    {
        if (sessions.TryGet(session, out var actor))
        {
            actor.Observer.EnterZone(zone);
        }
    }

    public void Abort(SessionId session)
    {
        if (sessions.TryGet(session, out var actor))
        {
            actor.RequestAbort(SessionCloseReason.InternalError);
        }
    }
}
