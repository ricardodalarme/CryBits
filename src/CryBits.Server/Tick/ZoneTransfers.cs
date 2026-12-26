using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Server.Options;
using CryBits.Server.Sessions;
using CryBits.Server.World;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Ticking;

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
    private readonly ServerOptions _options;
    private readonly ILogger _logger;

    internal ZoneTransfers(
        ISessionManager sessions,
        IWorldRuntime world,
        IContentReadiness content,
        CharacterLocations locations,
        MapCopySet copies,
        Replicator replicator,
        EventRouter router,
        ServerOptions options,
        ILogger logger)
    {
        _sessions = sessions;
        _world = world;
        _content = content;
        _locations = locations;
        _copies = copies;
        _replicator = replicator;
        _router = router;
        _options = options;
        _logger = logger;
    }

    private Dictionary<SessionId, SpawnedCharacter> _spawned => _locations.Spawned;

    private Dictionary<EntityKey, SpawnedCharacter> _lingering => _locations.Lingering;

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
        foreach (var pair in _spawned)
        {
            if (_world.FindZone(pair.Value.Zone) is { } zone
                && zone.World.Entities.IsAlive(pair.Value.Handle)
                && zone.World.Has<ZoneTransfer>(pair.Value.Handle)
                && zone.World.Read<ZoneTransfer>(pair.Value.Handle).HasTarget)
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
            Transfer(session, _spawned[session], tick);
        }

        _spawnScratch.Clear();

        // A character without a session travels too: its respawn may be in another zone.
        _lingeringScratch.Clear();
        foreach (var pair in _lingering)
        {
            if (_world.FindZone(pair.Value.Zone) is { } zone
                && zone.World.Entities.IsAlive(pair.Value.Handle)
                && zone.World.Has<ZoneTransfer>(pair.Value.Handle)
                && zone.World.Read<ZoneTransfer>(pair.Value.Handle).HasTarget)
            {
                _lingeringScratch.Add(pair.Key);
            }
        }

        _lingeringScratch.Sort(static (left, right) => left.Value.CompareTo(right.Value));

        foreach (var key in _lingeringScratch)
        {
            Transfer(null, _lingering[key], tick);
        }

        _lingeringScratch.Clear();
    }

    /// <summary>Finds the authored warp, tile or area, under the entity to the exact target the component names.</summary>
    private static bool TryFindWarp(
        ContentSnapshot content,
        in Position from,
        in ZoneTransfer transfer,
        out Direction facing)
    {
        facing = from.Facing;

        if (!content.Maps.TryGet(from.Map, out var sourceMap))
        {
            return false;
        }

        foreach (var warp in sourceMap.Definition.Warps)
        {
            if (warp.From == from.Tile
                && warp.Target.Map == transfer.TargetMap
                && warp.Target.Position == transfer.TargetPosition)
            {
                facing = warp.Target.Facing;
                return true;
            }
        }

        foreach (var area in sourceMap.Definition.Areas)
        {
            if (area.Warp is { } target
                && area.Kind == MapAreaKind.Warp
                && area.Rect.Contains(from.World)
                && target.Map == transfer.TargetMap
                && target.Position == transfer.TargetPosition)
            {
                facing = target.Facing;
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the entity is a dead player whose respawn tick has arrived.</summary>
    private static bool IsPlayerRespawnPending(CryBits.Simulation.Ecs.World world, EntityHandle handle, Tick tick)
    {
        if (!world.Has<PlayerProfile>(handle)
            || !world.Has<VitalPools>(handle)
            || !world.Read<VitalPools>(handle).IsDead
            || !world.Has<Spawn>(handle))
        {
            return false;
        }

        var spawn = world.Read<Spawn>(handle);
        return spawn.RespawnAtTick != 0 && spawn.RespawnAtTick <= tick.Value;
    }

    /// <summary>
    /// Resolves a pending respawn's destination from the class start in pinned content, never from the
    /// warp table: the class start tile or one of its four cardinal neighbours is the only valid target.
    /// </summary>
    private static bool TryResolveRespawnDestination(
        ContentSnapshot content,
        in PlayerProfile profile,
        in Spawn ledger,
        in ZoneTransfer transfer,
        out Position destination)
    {
        destination = default;
        if (!content.Definitions.Classes.TryGet(profile.Class, out var classDefinition))
        {
            return false;
        }

        var place = DeathPenalty.RecordedPlace(content.Maps, classDefinition, ledger.SpawnMap, ledger.SpawnTile);
        if (place.Map != transfer.TargetMap || !IsRespawnTile(place.Position, transfer.TargetPosition))
        {
            return false;
        }

        destination = new Position(place.Map, transfer.TargetPosition.ToWorldCenter(), place.Facing);
        return true;
    }

    /// <summary>Whether a respawn tile is the preferred start or one of its cardinal neighbours.</summary>
    private static bool IsRespawnTile(TilePosition start, TilePosition tile)
    {
        if (tile == start)
        {
            return true;
        }

        long dx = (long)tile.X - start.X;
        long dy = (long)tile.Y - start.Y;
        return (dx == 0 && (dy == 1 || dy == -1)) || (dy == 0 && (dx == 1 || dx == -1));
    }

    /// <summary>Logs an unavailable destination once per entity while its request stays pending.</summary>
    private void WarnUnavailableTransfer(EntityKey key, in ZoneTransfer transfer)
    {
        if (!_locations.UnavailableTransferWarnings.Add(key))
        {
            return;
        }

        _logger.LogWarning(
            "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the target zone or content is not ready, so the request stays pending.",
            key,
            transfer.TargetMap,
            transfer.TargetZone);
    }

    /// <summary>Clears a resolved or rejected pending transfer from the source zone.</summary>
    private static void ClearTransfer(ZoneState source, EntityHandle handle)
    {
        using var clear = source.World.Write<ZoneTransfer>(handle);
        clear.Value = default;
    }

    private void Transfer(SessionId? session, SpawnedCharacter spawned, Tick tick)
    {
        var source = _world.FindZone(spawned.Zone)!;
        var transfer = source.World.Read<ZoneTransfer>(spawned.Handle);

        var content = _content.Snapshot;
        if (content is null
            || !_content.IsContentReady
            || content.Revision != _content.ContentRevision)
        {
            WarnUnavailableTransfer(spawned.Key, transfer);
            return;
        }

        SessionActor? actor = null;
        if (session is { } owner && !_sessions.TryGet(owner, out actor))
        {
            ClearTransfer(source, spawned.Handle);
            _logger.LogWarning(
                "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the session is not available.",
                spawned.Key,
                transfer.TargetMap,
                transfer.TargetZone);
            return;
        }

        if (!content.Maps.TryGet(transfer.TargetMap, out var targetMap)
            || targetMap.Definition.Zone != transfer.TargetZone)
        {
            ClearTransfer(source, spawned.Handle);
            _logger.LogWarning(
                "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the map does not belong to that zone.",
                spawned.Key,
                transfer.TargetMap,
                transfer.TargetZone);
            return;
        }

        var from = source.World.Read<Position>(spawned.Handle);
        Position destination;
        if (transfer.State == TransferState.Committed)
        {
            // A committed transfer is an administrative teleport or a warp effect: it names its destination
            // directly instead of requiring an authored warp edge at the source tile.
            destination = new Position(transfer.TargetMap, transfer.TargetPosition.ToWorldCenter(), from.Facing);
        }
        else if (IsPlayerRespawnPending(source.World, spawned.Handle, tick))
        {
            if (!TryResolveRespawnDestination(
                    content,
                    source.World.Read<PlayerProfile>(spawned.Handle),
                    source.World.Read<Spawn>(spawned.Handle),
                    transfer,
                    out destination))
            {
                ClearTransfer(source, spawned.Handle);
                _logger.LogWarning(
                    "Entity {EntityKey} cannot respawn on map {MapId} in zone {ZoneId}; the pending respawn does not match the return place.",
                    spawned.Key,
                    transfer.TargetMap,
                    transfer.TargetZone);
                return;
            }
        }
        else
        {
            if (!TryFindWarp(content, from, transfer, out Direction facing))
            {
                ClearTransfer(source, spawned.Handle);
                _logger.LogWarning(
                    "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; no warp leads from map {SourceMap} tile {Tile} to that destination.",
                    spawned.Key,
                    transfer.TargetMap,
                    transfer.TargetZone,
                    from.Map,
                    from.Tile);
                return;
            }

            destination = new Position(transfer.TargetMap, transfer.TargetPosition.ToWorldCenter(), facing);
        }

        if (!FreeMovementKernel.Fits(
                new MapWalls(new MapCatalogCollision(content.Maps), transfer.TargetMap),
                destination.World,
                CharacterBody.Box))
        {
            ClearTransfer(source, spawned.Handle);
            _logger.LogWarning(
                "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the destination is blocked.",
                spawned.Key,
                transfer.TargetMap,
                transfer.TargetZone);
            return;
        }

        var copied = !targetMap.Definition.Copy.IsShared;
        var target = copied
            ? _copies.FindOrOpenCopy(content, targetMap.Definition, spawned.Key)
            : _world.FindZone(transfer.TargetZone);
        if (target is null && copied)
        {
            ClearTransfer(source, spawned.Handle);
            if (session is { } refused)
            {
                _copies.Notify(refused, content, "rpg.copy.full", "That place is full right now. Try again soon.");
            }

            return;
        }

        if (target is null || ReferenceEquals(target, source))
        {
            WarnUnavailableTransfer(spawned.Key, transfer);
            return;
        }

        _locations.UnavailableTransferWarnings.Remove(spawned.Key);
        ClearTransfer(source, spawned.Handle);
        var structuralStart = target.World.Changes.StructuralChanges.Length;
        var revisionStart = target.World.Revision;
        EntityHandle handle;
        try
        {
            handle = source.World.CopyTo(spawned.Handle, target.World);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(
                exception,
                "Entity {EntityKey} could not be copied to zone {ZoneId}; the character stays in its source zone.",
                spawned.Key,
                transfer.TargetZone);
            return;
        }

        var indexed = false;
        try
        {
            using (var write = target.World.Write<Position>(handle))
            {
                write.Value = destination;
            }

            // These name entities and places of the zone that was left.
            using (var write = target.World.Write<MovementState>(handle))
            {
                write.Value = new MovementState(0, write.Value.Mode, 0, Moving: false);
            }

            using (var write = target.World.Write<AttackState>(handle))
            {
                // A door does not end a fight, and the new place gives a moment of protection.
                var left = write.Value;
                write.Value = new AttackState(EntityHandle.None, 0, content.Rules.Combat.AttackCooldownTicks)
                {
                    FightUntilTick = left.FightUntilTick,
                    AggressionTick = left.AggressionTick,
                    ProtectedUntilTick = tick.Value
                        + ((long)content.Rules.FairPlay.ProtectionSeconds * _options.TickRate),
                };
            }

            using (var write = target.World.Write<ShopSession>(handle))
            {
                write.Value = default;
            }

            target.Spatial.Add(handle, destination, collidable: false);
            indexed = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (indexed)
            {
                target.Spatial.Remove(handle);
            }

            target.World.RollbackSpawn(handle, structuralStart, revisionStart);
            _logger.LogWarning(
                exception,
                "Entity {EntityKey} could not be prepared in zone {ZoneId}; the target copy was rolled back and the character stays in its source zone.",
                spawned.Key,
                transfer.TargetZone);
            return;
        }

        source.Spatial.Remove(spawned.Handle);
        _ = source.World.Destroy(spawned.Handle);

        var moved = new SpawnedCharacter(target.Id, spawned.Key, handle);
        if (session is not { } id || actor is null)
        {
            _lingering[spawned.Key] = moved;
            return;
        }

        _spawned[id] = moved;
        _router.Arriving(target.Id, handle, destination, tick);

        // The observer leaves with its aliases; replication registers it again in the new zone and the
        // client gets a full snapshot. The persistence binding stays: it is the same character.
        _replicator.MoveOut(id);
        actor.Observer.EnterZone(target.Id);
    }
}
