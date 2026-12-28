using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Server.Accounts;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Operations;
using CryBits.Server.Options;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Drain;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Zones;

/// <summary>
/// Knows which characters are in the world and brings them in and takes them out: spawn, linger, release and
/// the movement between zones at the tick boundary.
/// </summary>
public sealed class PlayerPlacement : ICharacterSpawnTickStep
{
    private readonly ISessionManager _sessions;
    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;
    private readonly CharacterSpawnQueue _spawnRequests;
    private readonly ICharacterSpawner _spawner;
    private readonly Func<Guid, bool> _isClaimed;
    private readonly TickCharacterPersistence _persistence;
    private readonly ISessionPresenceSink? _presence;
    private readonly TickRecorder? _recorder;
    private readonly ZoneDirectory _zones;
    private readonly MapCopySet _copies;
    private readonly CharacterLocations _locations;
    private readonly ZoneTransfers _transfers;
    private readonly AdminTeleporter _teleporter;
    private readonly StaffProfileRefresher? _staffProfiles;
    private readonly ObserverDirectory _observers;
    private readonly Replicator _replicator;
    private readonly EventRouter _router;
    private readonly ServerOptions _options;
    private readonly Func<Tick> _lastTick;
    private readonly ILogger _logger;

    internal PlayerPlacement(
        ISessionManager sessions,
        IWorldRuntime world,
        IContentReadiness content,
        CharacterSpawnQueue spawnRequests,
        ICharacterSpawner spawner,
        CharacterClaims? claims,
        TickCharacterPersistence persistence,
        ISessionPresenceSink? presence,
        TickRecorder? recorder,
        ZoneDirectory zones,
        MapCopySet copies,
        CharacterLocations locations,
        ZoneTransfers transfers,
        AdminTeleporter teleporter,
        ObserverDirectory observers,
        Replicator replicator,
        EventRouter router,
        ServerOptions options,
        Func<Tick> lastTick,
        ILogger logger,
        StaffProfileRefresher? staffProfiles = null
    )
    {
        _sessions = sessions;
        _world = world;
        _content = content;
        _spawnRequests = spawnRequests;
        _spawner = spawner;
        _isClaimed = claims is null ? static _ => false : claims.IsClaimed;
        _persistence = persistence;
        _presence = presence;
        _recorder = recorder;
        _zones = zones;
        _copies = copies;
        _locations = locations;
        _transfers = transfers;
        _teleporter = teleporter;
        _staffProfiles = staffProfiles;
        _observers = observers;
        _replicator = replicator;
        _router = router;
        _options = options;
        _lastTick = lastTick;
        _logger = logger;
    }

    private Dictionary<SessionId, SpawnedCharacter> Spawned => _locations.Spawned;

    private Dictionary<EntityKey, SpawnedCharacter> Lingering => _locations.Lingering;

    private readonly List<SessionId> _releaseScratch = [];
    private readonly List<SessionActor> _evictScratch = [];
    private readonly List<CharacterSpawnTicket> _spawnTickets = [];
    private readonly List<SessionId> _spawnScratch = [];
    private readonly List<EntityKey> _lingeringScratch = [];

    /// <inheritdoc />
    /// <remarks>
    /// Runs on the tick thread before ingress and any zone system. Closed or draining sessions are removed
    /// from every zone first, then pending spawn requests are materialized; every result is delivered as an
    /// immutable message to the session inbox.
    /// </remarks>
    public void ExecuteSpawnRequests(Tick tick)
    {
        PruneReleasedSpawns(tick);
        _teleporter.Apply(tick);
        _staffProfiles?.Apply(tick);
        _transfers.Run(tick);
        // After the transfers, so a copy runs one tick with the leaver on its way out and cancels its trade.
        _copies.ExpelFromCopies();
        _copies.CloseEmptyCopies(tick);

        _spawnTickets.Clear();
        var count = _spawnRequests.Drain(_spawnTickets);

        for (var index = 0; index < count; index++)
        {
            SpawnOne(_spawnTickets[index], tick);
        }

        _spawnTickets.Clear();
    }

    /// <summary>Releases every observer whose session is gone or no longer simulates.</summary>
    internal void PruneClosedSessions()
    {
        if (_observers.Count == 0)
        {
            return;
        }

        _releaseScratch.Clear();

        foreach (var session in _observers.Sessions)
        {
            if (
                !_sessions.TryGet(session, out var actor)
                || actor.HasDisconnected
                || actor.State is SessionState.Draining or SessionState.Closed
            )
            {
                _releaseScratch.Add(session);
            }
        }

        for (var index = 0; index < _releaseScratch.Count; index++)
        {
            ReleaseObserver(_releaseScratch[index]);
        }

        _releaseScratch.Clear();
    }

    /// <summary>Releases every observer and every character. Idempotent.</summary>
    internal void ReleaseAll()
    {
        if (_observers.Count > 0)
        {
            _releaseScratch.Clear();
            foreach (var session in _observers.Sessions)
            {
                _releaseScratch.Add(session);
            }

            for (var index = 0; index < _releaseScratch.Count; index++)
            {
                ReleaseObserver(_releaseScratch[index]);
            }

            _releaseScratch.Clear();
        }

        // A request for a session that never registered an observer still has to be dropped.
        _replicator.DropKeyframeRequests();
        ReleaseAllSpawns();
    }

    /// <summary>
    /// Disconnects the players of a faulted zone without saving anything of the failed tick, so they return
    /// to their last good snapshot when they log in again.
    /// </summary>
    internal void EvictZone(ZoneId id, Tick tick)
    {
        // Visit sessions in ascending identity order so two hosts disconnect the same players in the same
        // order, and skip a session that is already aborting or gone.
        _evictScratch.Clear();
        foreach (var actor in _sessions.Sessions)
        {
            if (actor.AbortReason == SessionCloseReason.None && !actor.HasDisconnected)
            {
                _evictScratch.Add(actor);
            }
        }

        _evictScratch.Sort(TickSessions.SessionActorOrder.Instance);

        for (var index = 0; index < _evictScratch.Count; index++)
        {
            var actor = _evictScratch[index];
            var spawnedHere = Spawned.TryGetValue(actor.Id, out var spawned) && spawned.Zone == id;
            if (!spawnedHere && actor.Observer.Zone != id)
            {
                continue;
            }

            _router.Reject(
                actor.Id,
                ProtocolErrorCode.Internal,
                "This area had an error and restarted. Please log in again."
            );
            actor.RequestAbort(SessionCloseReason.InternalError);

            if (spawnedHere)
            {
                DespawnSpawned(actor.Id, spawned.Zone, spawned.Key, spawned.Handle, tick);
            }

            ReleaseObserver(actor.Id);
        }

        _evictScratch.Clear();

        if (Lingering.Count > 0)
        {
            _lingeringScratch.Clear();
            foreach (var pair in Lingering)
            {
                if (pair.Value.Zone == id)
                {
                    _lingeringScratch.Add(pair.Key);
                }
            }

            for (var index = 0; index < _lingeringScratch.Count; index++)
            {
                var key = _lingeringScratch[index];
                if (Lingering.Remove(key, out var entry))
                {
                    DespawnEntity(entry.Zone, entry.Key, entry.Handle, tick);
                }
            }

            _lingeringScratch.Clear();
        }
    }

    /// <summary>Retires every tick-side fact of a session.</summary>
    private void ReleaseObserver(SessionId session)
    {
        if (_replicator.TryRemoveObserver(session, out var entry))
        {
            // A character that stays in the world keeps its binding and its place in its party.
            if (KeepsCharacter(session, entry.CharacterKey))
            {
                _replicator.Release(session);
                return;
            }

            _persistence.Roster.UnbindCharacter(entry.CharacterKey);

            // The character leaves the world: the presence seam tells the world-scoped aggregates (the party
            // registry today) that its durable member is offline, so a disconnected player cannot stay
            // "online" in a registry no tick can repair.
            _presence?.SessionReleased(entry.CharacterKey, _lastTick());
        }

        _replicator.Release(session);
    }

    private void SpawnOne(CharacterSpawnTicket ticket, Tick tick)
    {
        if (
            !_sessions.TryGet(ticket.SessionId, out var actor)
            || actor.HasDisconnected
            || actor.State is SessionState.Draining or SessionState.Closed
            || actor.State != SessionState.EnteringZone
        )
        {
            return;
        }

        if (_world.FindZone(ticket.Zone) is not { } zone)
        {
            DeliverSpawnFailure(ticket, CharacterErrors.ContentNotReady, "The requested zone is not simulated.");
            return;
        }

        var live = _content.Snapshot;
        if (live is null || live.Revision != ticket.Content.Revision)
        {
            DeliverSpawnFailure(
                ticket,
                CharacterErrors.ContentNotReady,
                "Live content changed after the handshake pinned its revision."
            );
            return;
        }

        if (Lingering.Remove(ticket.Spawn.Key, out var lingering))
        {
            if (
                _world.FindZone(lingering.Zone) is { } lingeringZone
                && lingeringZone.World.Entities.IsAlive(lingering.Handle)
            )
            {
                if (!_persistence.Roster.Return(lingering.Key))
                {
                    _ = _persistence.Roster.EnsureCharacterBound(lingering.Key, ticket.Spawn.Record);
                }

                Spawned[ticket.SessionId] = new SpawnedCharacter(lingering.Zone, lingering.Key, lingering.Handle);
                _recorder?.Joined(ticket.SessionId, ticket.Spawn.Record);
                _spawner.Returned(live, ticket.Spawn);

                if (
                    !actor.TryEnqueue(
                        new SessionMessage.CharacterSpawned(lingering.Zone, lingering.Handle, lingering.Key)
                    )
                )
                {
                    Spawned.Remove(ticket.SessionId);
                    _recorder?.Left(ticket.SessionId);
                    if (ShouldLinger(lingering.Zone, lingering.Handle, tick))
                    {
                        Linger(lingering);
                    }
                    else
                    {
                        DespawnEntity(lingering.Zone, lingering.Key, lingering.Handle, tick);
                    }
                }

                return;
            }

            _persistence.Roster.UnbindCharacter(lingering.Key);
            _presence?.SessionReleased(lingering.Key, tick);
        }

        if (TryFindLiveEntityKey(ticket.Spawn.Key, out _))
        {
            DeliverSpawnFailure(
                ticket,
                CharacterErrors.AlreadyOnline,
                "The character is already live in a simulated zone."
            );
            return;
        }

        var spawn = _persistence.Ledger.ReturnPending(ticket.Spawn);
        zone = _copies.PlaceInCopy(zone, ticket.Content, ref spawn);
        var spawned = _spawner.Spawn(zone, ticket.Content, spawn, tick);
        if (spawned.IsFailure)
        {
            DeliverSpawnFailure(ticket, spawned.Error.Code, spawned.Error.Message);
            return;
        }

        var handle = spawned.Value;
        Protect(zone, handle, ticket.Content, tick);
        _ = _persistence.Roster.EnsureCharacterBound(spawn.Key, spawn.Record);
        Spawned[ticket.SessionId] = new SpawnedCharacter(zone.Id, ticket.Spawn.Key, handle);
        _recorder?.Joined(ticket.SessionId, ticket.Spawn.Record);

        if (!actor.TryEnqueue(new SessionMessage.CharacterSpawned(zone.Id, handle, ticket.Spawn.Key)))
        {
            DespawnSpawned(ticket.SessionId, zone.Id, ticket.Spawn.Key, handle, tick);
            _logger.LogWarning(
                "Session {SessionId} closed before its character spawn result could be delivered; the spawn was rolled back.",
                ticket.SessionId
            );
        }
    }

    /// <summary>Gives a character that just entered the world a moment that players cannot hit.</summary>
    private void Protect(ZoneState zone, EntityHandle handle, ContentSnapshot content, Tick tick)
    {
        if (!zone.World.Has<AttackState>(handle))
        {
            return;
        }

        using var write = zone.World.Write<AttackState>(handle);
        write.Value = write.Value with
        {
            ProtectedUntilTick = tick.Value + ((long)content.Rules.FairPlay.ProtectionSeconds * _options.TickRate),
        };
    }

    private void DeliverSpawnFailure(CharacterSpawnTicket ticket, string code, string detail)
    {
        if (
            !_sessions.TryGet(ticket.SessionId, out var actor)
            || actor.State is SessionState.Draining or SessionState.Closed
            || actor.HasDisconnected
        )
        {
            return;
        }

        if (!actor.TryEnqueue(new SessionMessage.CharacterSpawnFailed(ticket.Zone, code, detail)))
        {
            _logger.LogWarning(
                "Session {SessionId} could not receive its character spawn failure {ErrorCode}.",
                ticket.SessionId,
                code
            );
        }
    }

    private bool TryFindLiveEntityKey(EntityKey key, out EntityHandle handle)
    {
        foreach (var plan in _zones.Zones)
        {
            var world = plan.Zone.World;
            foreach (var candidate in world.Entities.Alive())
            {
                if (world.Entities.Key(candidate).Equals(key))
                {
                    handle = candidate;
                    return true;
                }
            }
        }

        handle = EntityHandle.None;
        return false;
    }

    private void PruneReleasedSpawns(Tick tick)
    {
        if (Spawned.Count > 0)
        {
            _spawnScratch.Clear();
            foreach (var pair in Spawned)
            {
                if (
                    !_sessions.TryGet(pair.Key, out var actor)
                    || actor.HasDisconnected
                    || actor.State is SessionState.Draining or SessionState.Closed
                    || actor.AbortReason != SessionCloseReason.None
                )
                {
                    _spawnScratch.Add(pair.Key);
                }
            }

            for (var index = 0; index < _spawnScratch.Count; index++)
            {
                var session = _spawnScratch[index];
                if (Spawned.TryGetValue(session, out var entry))
                {
                    if (ShouldLinger(entry.Zone, entry.Handle, tick))
                    {
                        Spawned.Remove(session);
                        _recorder?.Left(session);
                        Linger(entry);
                    }
                    else
                    {
                        DespawnSpawned(session, entry.Zone, entry.Key, entry.Handle, tick);
                    }
                }
            }

            _spawnScratch.Clear();
        }

        if (Lingering.Count == 0)
        {
            return;
        }

        _lingeringScratch.Clear();
        foreach (var pair in Lingering)
        {
            if (!ShouldLinger(pair.Value.Zone, pair.Value.Handle, tick))
            {
                _lingeringScratch.Add(pair.Key);
            }
        }

        for (var index = 0; index < _lingeringScratch.Count; index++)
        {
            var key = _lingeringScratch[index];
            if (_persistence.Roster.TryReleaseLingering(key, _isClaimed) && Lingering.Remove(key, out var entry))
            {
                DespawnEntity(entry.Zone, entry.Key, entry.Handle, tick);
            }
        }

        _lingeringScratch.Clear();
    }

    /// <summary>Whether a disconnected character must remain in the world because it is still in combat.</summary>
    private bool ShouldLinger(ZoneId zoneId, EntityHandle handle, Tick tick)
    {
        if (_world.FindZone(zoneId) is not { } zone || !zone.World.Entities.IsAlive(handle))
        {
            return false;
        }

        // Wait one tick for DeathSystem to respawn a corpse that died while lingering, then despawn it cleanly.
        if (zone.World.Has<VitalPools>(handle) && zone.World.Read<VitalPools>(handle).IsDead)
        {
            return true;
        }

        return zone.Content.Rules.FairPlay.LingerInCombat
            && zone.World.Has<AttackState>(handle)
            && zone.World.Read<AttackState>(handle).FightUntilTick > tick.Value;
    }

    private void ReleaseAllSpawns()
    {
        if (Spawned.Count > 0)
        {
            _spawnScratch.Clear();
            foreach (var session in Spawned.Keys)
            {
                _spawnScratch.Add(session);
            }

            for (var index = 0; index < _spawnScratch.Count; index++)
            {
                var session = _spawnScratch[index];
                if (Spawned.TryGetValue(session, out var entry))
                {
                    DespawnSpawned(session, entry.Zone, entry.Key, entry.Handle, _lastTick());
                }
            }

            _spawnScratch.Clear();
        }

        if (Lingering.Count == 0)
        {
            return;
        }

        _lingeringScratch.Clear();
        foreach (var key in Lingering.Keys)
        {
            _lingeringScratch.Add(key);
        }

        for (var index = 0; index < _lingeringScratch.Count; index++)
        {
            var key = _lingeringScratch[index];
            if (Lingering.Remove(key, out var entry))
            {
                DespawnEntity(entry.Zone, entry.Key, entry.Handle, _lastTick());
            }
        }

        _lingeringScratch.Clear();
    }

    private void DespawnSpawned(SessionId session, ZoneId zoneId, EntityKey key, EntityHandle handle, Tick tick)
    {
        Spawned.Remove(session);
        _recorder?.Left(session);
        DespawnEntity(zoneId, key, handle, tick);
    }

    private void DespawnEntity(ZoneId zoneId, EntityKey key, EntityHandle handle, Tick tick)
    {
        _locations.UnavailableTransferWarnings.Remove(key);

        if (_world.FindZone(zoneId) is { } zone && zone.World.Entities.IsAlive(handle))
        {
            try
            {
                zone.Spatial.Remove(handle);
            }
            catch (InvalidOperationException)
            {
                // The index already dropped the handle; the entity is still destroyed below.
            }

            _ = zone.World.Destroy(handle);
        }

        _persistence.Roster.Release(key);
        _presence?.SessionReleased(key, tick);
    }

    private void Linger(SpawnedCharacter character)
    {
        Lingering[character.Key] = character;
        _persistence.Roster.Linger(character.Key);
    }

    /// <summary>Whether a session's character stays in the world after the session goes.</summary>
    private bool KeepsCharacter(SessionId session, EntityKey key) =>
        Lingering.ContainsKey(key)
        || (Spawned.TryGetValue(session, out var spawned) && ShouldLinger(spawned.Zone, spawned.Handle, _lastTick()));
}
