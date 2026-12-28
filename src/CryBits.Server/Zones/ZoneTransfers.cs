using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Sessions;
using CryBits.Simulation.Game;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Zones;

/// <summary>
/// Moves every character that warped or respawns into another zone, between ticks.
/// </summary>
internal sealed class ZoneTransfers
{
    private readonly ISessionManager _sessions;
    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;
    private readonly CharacterLocations _locations;
    private readonly MapCopySet _copies;
    private readonly Replicator _replicator;
    private readonly EventRouter _router;
    private readonly IZoneTravel _rules;
    private readonly ZoneTransit _transit;
    private readonly ILogger _logger;

    internal ZoneTransfers(
        ISessionManager sessions,
        IWorldRuntime world,
        IContentReadiness content,
        CharacterLocations locations,
        MapCopySet copies,
        Replicator replicator,
        EventRouter router,
        IZoneTravel rules,
        ZoneTransit transit,
        ILogger logger
    )
    {
        _sessions = sessions;
        _world = world;
        _content = content;
        _locations = locations;
        _copies = copies;
        _replicator = replicator;
        _router = router;
        _rules = rules;
        _transit = transit;
        _logger = logger;
    }

    private Dictionary<SessionId, SpawnedCharacter> Spawned => _locations.Spawned;

    private Dictionary<EntityKey, SpawnedCharacter> Lingering => _locations.Lingering;

    private readonly List<SessionId> _spawnScratch = [];
    private readonly List<EntityKey> _lingeringScratch = [];

    /// <summary>
    /// Moves every character that stepped on a warp or requested a cross-zone respawn to its target zone,
    /// between ticks, so it is always in exactly one place. A target whose zone or content is not available
    /// yet keeps the request pending and warns once; a request that names an invalid destination is cleared.
    /// </summary>
    internal void Run(Tick tick)
    {
        _spawnScratch.Clear();
        foreach (var pair in Spawned)
        {
            if (_world.FindZone(pair.Value.Zone) is { } zone && _rules.TryGetRequest(zone, pair.Value.Handle, out _))
            {
                _spawnScratch.Add(pair.Key);
            }
            else
            {
                _locations.UnavailableTransferWarnings.Remove(pair.Value.Key);
            }
        }

        _spawnScratch.Sort(static (left, right) => left.Value.CompareTo(right.Value));

        foreach (var session in _spawnScratch)
        {
            Transfer(session, Spawned[session], tick);
        }

        _spawnScratch.Clear();

        // A character without a session travels too: its respawn may be in another zone.
        _lingeringScratch.Clear();
        foreach (var pair in Lingering)
        {
            if (_world.FindZone(pair.Value.Zone) is { } zone && _rules.TryGetRequest(zone, pair.Value.Handle, out _))
            {
                _lingeringScratch.Add(pair.Key);
            }
        }

        _lingeringScratch.Sort(static (left, right) => left.Value.CompareTo(right.Value));

        foreach (var key in _lingeringScratch)
        {
            Transfer(null, Lingering[key], tick);
        }

        _lingeringScratch.Clear();
    }

    private void WarnUnavailableTransfer(EntityKey key, in TravelRequest request)
    {
        if (!_locations.UnavailableTransferWarnings.Add(key))
        {
            return;
        }

        _logger.LogWarning(
            "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the target zone or content is not ready, so the request stays pending.",
            key,
            request.Map,
            request.Zone
        );
    }

    // Moves one committed player into the target zone; a refused or failed move leaves it where it was.
    private void Transfer(SessionId? session, SpawnedCharacter spawned, Tick tick)
    {
        var source = _world.FindZone(spawned.Zone)!;
        _ = _rules.TryGetRequest(source, spawned.Handle, out var request);

        var content = _content.Snapshot;
        if (content is null || !_content.IsContentReady || content.Revision != _content.ContentRevision)
        {
            WarnUnavailableTransfer(spawned.Key, request);
            return;
        }

        SessionActor? actor = null;
        if (session is { } owner && !_sessions.TryGet(owner, out actor))
        {
            _rules.Clear(source, spawned.Handle);
            _logger.LogWarning(
                "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the session is not available.",
                spawned.Key,
                request.Map,
                request.Zone
            );
            return;
        }

        var travel = _transit.Travel(source, spawned.Handle, spawned.Key, content, tick);
        if (travel.OpenedCopy)
        {
            _copies.LogOpened(travel.Request.Map, travel.Target?.Id);
        }

        switch (travel.Status)
        {
            case TravelStatus.Waiting:
                WarnUnavailableTransfer(spawned.Key, request);
                return;
            case TravelStatus.Refused:
                _logger.LogWarning(
                    "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; {Reason}.",
                    spawned.Key,
                    request.Map,
                    request.Zone,
                    travel.Reason
                );
                return;
            case TravelStatus.Full:
                _logger.LogWarning(
                    "No copy of map {MapId} opened for {EntityKey}: all copies are in use.",
                    request.Map,
                    spawned.Key
                );
                if (session is { } refused)
                {
                    _copies.Notify(refused, content, "rpg.copy.full", "That place is full right now. Try again soon.");
                }

                return;
            case TravelStatus.Failed:
                _logger.LogWarning(
                    travel.Exception,
                    "Entity {EntityKey} could not be carried to zone {ZoneId}; the character stays in its source zone.",
                    spawned.Key,
                    request.Zone
                );
                return;
        }

        _locations.UnavailableTransferWarnings.Remove(spawned.Key);
        var target = travel.Target!;
        var moved = new SpawnedCharacter(target.Id, spawned.Key, travel.Handle);
        if (session is not { } id || actor is null)
        {
            Lingering[spawned.Key] = moved;
            return;
        }

        Spawned[id] = moved;
        _router.Arriving(target.Id, travel.Handle, travel.Destination, tick);

        // The observer leaves with its aliases; replication registers it again in the new zone and the
        // client gets a full snapshot. The persistence binding stays: it is the same character.
        _replicator.MoveOut(id);
        actor.Observer.EnterZone(target.Id);
    }
}
