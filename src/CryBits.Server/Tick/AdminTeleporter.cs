using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Server.Admin;
using CryBits.Server.Sessions;
using CryBits.Server.World;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Ticking;

/// <summary>
/// Applies queued administrative teleports at the tick boundary.
/// </summary>
internal sealed class AdminTeleporter
{
    private readonly ISessionManager _sessions;
    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;
    private readonly AdminTeleportQueue _adminTeleports;
    private readonly CharacterLocations _locations;
    private readonly ILogger _logger;

    internal AdminTeleporter(
        ISessionManager sessions,
        IWorldRuntime world,
        IContentReadiness content,
        AdminTeleportQueue adminTeleports,
        CharacterLocations locations,
        ILogger logger)
    {
        _sessions = sessions;
        _world = world;
        _content = content;
        _adminTeleports = adminTeleports;
        _locations = locations;
        _logger = logger;
    }

    private Dictionary<SessionId, SpawnedCharacter> _spawned => _locations.Spawned;

    /// <summary>
    /// Applies queued administrative teleports at the tick boundary.
    /// </summary>
    /// <remarks>
    /// A same-zone teleport validates collision and rewrites the authoritative position and spatial index
    /// immediately. A cross-zone teleport writes a committed <see cref="ZoneTransfer"/> so the ordinary
    /// transfer path copies the character between zones and keeps the observer, persistence binding and
    /// spatial index consistent. An invalid destination leaves the character where it is and is logged.
    /// </remarks>
    internal void Apply(Tick tick)
    {
        var pending = _adminTeleports.Drain();
        if (pending.Length == 0)
        {
            return;
        }

        var content = _content.Snapshot;
        if (content is null)
        {
            _logger.LogWarning(
                "Dropped {Count} admin teleport request(s) at tick {Tick} because no live content is published.",
                pending.Length,
                tick.Value);
            return;
        }

        foreach (var request in pending)
        {
            SessionId? foundSession = null;
            var spawned = default(SpawnedCharacter);
            foreach (var pair in _spawned)
            {
                if (!_sessions.TryGet(pair.Key, out var actor)
                    || actor.HasDisconnected
                    || actor.State != SessionState.Active
                    || actor.CharacterId != request.CharacterId
                    || actor.AccountId != request.AccountId)
                {
                    continue;
                }

                foundSession = pair.Key;
                spawned = pair.Value;
                break;
            }

            if (foundSession is not { } session
                || _world.FindZone(spawned.Zone) is not { } source
                || !source.World.Entities.IsAlive(spawned.Handle))
            {
                _logger.LogDebug(
                    "Admin teleport of character {CharacterId} skipped at tick {Tick}: the character is not active in a simulated zone.",
                    request.CharacterId,
                    tick.Value);
                continue;
            }

            if (!content.Maps.TryGet(request.Map, out var targetMap))
            {
                _logger.LogWarning(
                    "Admin teleport of character {CharacterId} skipped at tick {Tick}: map {MapId} is not part of the live content.",
                    request.CharacterId,
                    tick.Value,
                    request.Map.Value);
                continue;
            }

            var targetZone = targetMap.Definition.Zone;
            if (_world.FindZone(targetZone) is null)
            {
                _logger.LogWarning(
                    "Admin teleport of character {CharacterId} skipped at tick {Tick}: zone {ZoneId} is not simulated.",
                    request.CharacterId,
                    tick.Value,
                    targetZone);
                continue;
            }

            if (targetMap.Definition.Copy.IsShared
                ? source.CopyOf.IsEmpty && targetZone == source.Id
                : source.CopyOf == request.Map)
            {
                var current = source.World.Read<Position>(spawned.Handle);
                var destination = new Position(
                    request.Map,
                    request.Tile.ToWorldCenter(),
                    current.Facing);
                if (!FreeMovementKernel.Fits(
                        new MapWalls(new MapCatalogCollision(content.Maps), request.Map),
                        destination.World,
                        CharacterBody.Box))
                {
                    _logger.LogWarning(
                        "Admin teleport of character {CharacterId} skipped at tick {Tick}: destination tile {Tile} on map {MapId} is blocked.",
                        request.CharacterId,
                        tick.Value,
                        request.Tile,
                        request.Map.Value);
                    continue;
                }

                if (!source.World.Has<MovementState>(spawned.Handle)
                    || !source.World.Has<AttackState>(spawned.Handle))
                {
                    _logger.LogWarning(
                        "Admin teleport of character {CharacterId} skipped at tick {Tick}: the character is missing movement or combat state.",
                        request.CharacterId,
                        tick.Value);
                    continue;
                }

                var originalMovement = source.World.Read<MovementState>(spawned.Handle);
                var originalCombat = source.World.Read<AttackState>(spawned.Handle);
                var spatialRemoved = false;
                var spatialAdded = false;
                try
                {
                    source.Spatial.Remove(spawned.Handle);
                    spatialRemoved = true;

                    using (var position = source.World.Write<Position>(spawned.Handle))
                    {
                        position.Value = destination;
                    }

                    using (var movement = source.World.Write<MovementState>(spawned.Handle))
                    {
                        movement.Value = new MovementState(0, movement.Value.Mode, 0, Moving: false);
                    }

                    using (var combat = source.World.Write<AttackState>(spawned.Handle))
                    {
                        combat.Value = new AttackState(
                            EntityHandle.None,
                            0,
                            content.Rules.Combat.AttackCooldownTicks);
                    }

                    source.Spatial.Add(spawned.Handle, destination, collidable: false);
                    spatialAdded = true;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    RollbackSameZoneTeleport(
                        source,
                        spawned.Handle,
                        current,
                        originalMovement,
                        originalCombat,
                        spatialRemoved,
                        spatialAdded,
                        exception,
                        request.CharacterId,
                        tick.Value);
                }

                continue;
            }

            // Cross-zone: reuse the transfer path with a committed state, which skips the authored-warp
            // requirement and moves the entity when TransferWarped runs later in this same tick.
            using (var transfer = source.World.Write<ZoneTransfer>(spawned.Handle))
            {
                transfer.Value = new ZoneTransfer(
                    targetZone,
                    request.Map,
                    request.Tile,
                    TransferState.Committed);
            }

            _ = session;
        }
    }

    /// <summary>Restores a same-zone admin teleport that failed after mutating components or the spatial index.</summary>
    private void RollbackSameZoneTeleport(
        CryBits.Simulation.Zones.ZoneState zone,
        EntityHandle handle,
        Position originalPosition,
        MovementState originalMovement,
        AttackState originalCombat,
        bool spatialRemoved,
        bool spatialAdded,
        Exception source,
        Guid characterId,
        long tick)
    {
        try
        {
            if (zone.World.Entities.IsAlive(handle))
            {
                using (var position = zone.World.Write<Position>(handle))
                {
                    position.Value = originalPosition;
                }

                using (var movement = zone.World.Write<MovementState>(handle))
                {
                    movement.Value = originalMovement;
                }

                using (var combat = zone.World.Write<AttackState>(handle))
                {
                    combat.Value = originalCombat;
                }
            }
        }
        catch (Exception rollback) when (rollback is not OutOfMemoryException)
        {
            _logger.LogError(
                rollback,
                "Rolling back the admin teleport components of character {CharacterId} at tick {Tick} failed.",
                characterId,
                tick);
        }

        if (!spatialRemoved)
        {
            _logger.LogWarning(
                source,
                "Admin teleport of character {CharacterId} at tick {Tick} failed; the character stays in its source position.",
                characterId,
                tick);
            return;
        }

        try
        {
            if (spatialAdded)
            {
                zone.Spatial.Remove(handle);
            }

            zone.Spatial.Add(handle, originalPosition, collidable: false);
        }
        catch (Exception rollback) when (rollback is not OutOfMemoryException)
        {
            _logger.LogError(
                rollback,
                "Restoring the spatial entry of character {CharacterId} after a failed admin teleport at tick {Tick} failed.",
                characterId,
                tick);
        }

        _logger.LogWarning(
            source,
            "Admin teleport of character {CharacterId} at tick {Tick} failed; the character was restored to its source position.",
            characterId,
            tick);
    }
}
