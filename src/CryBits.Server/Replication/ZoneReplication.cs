using System.Buffers;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Sessions;
using CryBits.Server.Zones;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Replication;

/// <summary>Passes what the zones report to the replicator, the interest sets and the event router.</summary>
internal sealed class ZoneReplication(
    Replicator replicator,
    ObserverDirectory observers,
    InterestManager interest,
    ISnapshotService snapshots,
    EventRouter router,
    ISessionManager sessions,
    OutboundSends sends,
    Action<Guid> forgetMapView
) : IZoneReplication
{
    public void Open(ZoneState zone)
    {
        replicator.AddZone(zone);
        interest.RegisterZone(zone);
    }

    public void Close(ZoneId zone)
    {
        _ = interest.UnregisterZone(zone);
        replicator.RemoveZone(zone);
        snapshots.Release(zone);
    }

    // The observer leaves with its aliases; replication registers it again in the new zone and the client gets a
    // full snapshot. The persistence binding stays: it is the same character.
    public void Moved(SessionId session, ZoneId zone, EntityHandle who, Position at, Tick tick)
    {
        router.Arriving(zone, who, at, tick);
        replicator.MoveOut(session);
    }

    public void CollectWatchers(List<SessionId> into)
    {
        foreach (var session in observers.Sessions)
        {
            into.Add(session);
        }
    }

    public bool TryForget(SessionId session, out EntityKey character)
    {
        var removed = replicator.TryRemoveObserver(session, out var entry);
        character = removed ? entry.CharacterKey : default;
        forgetMapView(session.Value);
        return removed;
    }

    public void Release(SessionId session) => replicator.Release(session);

    public void DropKeyframeRequests() => replicator.DropKeyframeRequests();

    public void Reject(SessionId session, ProtocolErrorCode code, string detail) =>
        router.Reject(session, code, detail);

    public void Notify(SessionId session, ContentSnapshot content, string key, string fallback)
    {
        if (!sessions.TryGetFrames(session, out var frames))
        {
            return;
        }

        var text = content.Localization.TryGet(new LocalizationKey(key), out var localized) ? localized : fallback;
        var payload = new ArrayBufferWriter<byte>(128);
        if (!MessageRegistry.TryWrite(MessageIds.ServerNotice, new ServerNotice(text), payload))
        {
            return;
        }

        var send = frames.SendAsync(MessageIds.ServerNotice, MessageChannel.Control, payload.WrittenMemory);
        if (!send.IsCompletedSuccessfully)
        {
            _ = sends.ObserveAsync(send.AsTask(), session);
        }
    }
}
