using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Death;

/// <summary>
/// Manages player respawn ledgers, return-place selection, free-tile search, cross-zone respawn
/// transfers, and stale-ledger cleanup.
/// </summary>
internal sealed class PlayerRespawner
{
    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;
    private ZoneSpatialIndex? _collisionSpatial;

    /// <summary>Forgets a recorded death place once the living player walks back close to it.</summary>
    internal static void ForgetReachedDeathPlace(World world, EntityHandle handle)
    {
        if (!world.Has<PlayerProfile>(handle))
        {
            return;
        }

        if (!DeathPlace.TryGet(world, handle, out var map, out var tile))
        {
            return;
        }

        var at = world.Read<Position>(handle);
        if (
            at.Map == map
            && Math.Abs((long)at.Tile.X - tile.X) <= DeathPlace.ReachTiles
            && Math.Abs((long)at.Tile.Y - tile.Y) <= DeathPlace.ReachTiles
        )
        {
            DeathPlace.Forget(world, handle);
        }
    }

    /// <summary>
    /// Clears a respawn ledger left behind by an external revive, so the next death is not instant.
    /// </summary>
    internal static void ClearStaleLedger(in SystemContext context, World world, EntityHandle handle, bool isNpc)
    {
        if (world.Has<Spawn>(handle))
        {
            var spawn = world.Read<Spawn>(handle);
            if (spawn.RespawnAtTick != 0)
            {
                using (var write = world.Write<Spawn>(handle))
                {
                    write.Value = spawn with { RespawnAtTick = 0 };
                }

                // An external revive cancels only the cross-zone respawn request this player wrote; a warp
                // that happened to be pending in the same window is left for the host.
                if (!isNpc)
                {
                    CancelRespawnTransfer(context, world, handle);
                }
            }
        }

        if (isNpc)
        {
            var npc = world.Read<NpcState>(handle);
            if (npc.RespawnTick != 0)
            {
                using var write = world.Write<NpcState>(handle);
                write.Value = npc with { RespawnTick = 0 };
            }
        }
    }

    /// <summary>Writes or stages the player respawn binding.</summary>
    internal static void Schedule(in SystemContext context, World world, EntityHandle handle, long respawnAt)
    {
        // Decided here: a return place in another zone is reached after the map that chose it is left behind.
        var position = world.Read<Position>(handle);
        var spawnTile = position.Tile;
        MapId spawnMap = default;

        if (world.Has<PlayerProfile>(handle))
        {
            var place = ResolveReturnPlace(context, world, handle);
            spawnTile = place.Position;
            spawnMap = place.Map;
        }

        if (world.Has<Spawn>(handle))
        {
            var spawn = world.Read<Spawn>(handle);
            using var write = world.Write<Spawn>(handle);
            write.Value = spawn with { SpawnTile = spawnTile, RespawnAtTick = respawnAt, SpawnMap = spawnMap };
            return;
        }

        var structural = context.Structural;
        if (structural is null)
        {
            return;
        }

        structural.AddComponent(
            new AddComponentCommand<Spawn>(
                handle,
                new Spawn(ContentId<NpcDefinition>.Empty, spawnTile, 0, respawnAt, spawnMap)
            )
        );
    }

    /// <summary>Chooses the return map, tile, and facing for a dead player.</summary>
    internal static WarpTarget ResolveReturnPlace(in SystemContext context, World world, EntityHandle handle)
    {
        var position = world.Read<Position>(handle);
        if (!context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(handle).Class, out var definition))
        {
            return new WarpTarget(default, position.Tile, position.Facing);
        }

        var deathMap = DeathRewards.DeathMap(context, world, handle);
        if (deathMap?.Death.Respawn is { } forced)
        {
            return forced;
        }

        if (
            RespawnPlace.TryGet(world, handle, out var boundMap, out var boundTile)
            && context.Content.Maps.TryGet(boundMap, out var target)
            && target.Definition.Contains(boundTile)
            && target.Definition.Copy.IsShared
        )
        {
            return new WarpTarget(boundMap, boundTile, definition.StartDirection);
        }

        return DeathPenalty.ReturnPlace(deathMap, definition);
    }

    /// <summary>Restores a player at a free class-start tile and clears the death ledger.</summary>
    internal void Respawn(in SystemContext context, World world, EntityHandle handle, in Spawn spawn)
    {
        var position = world.Read<Position>(handle);
        var map = position.Map;
        var tile = spawn.SpawnTile;
        var facing = position.Facing;

        if (
            world.Has<PlayerProfile>(handle)
            && context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(handle).Class, out var definition)
        )
        {
            var place = DeathPenalty.RecordedPlace(context.Content.Maps, definition, spawn.SpawnMap, spawn.SpawnTile);
            map = place.Map;
            tile = place.Position;
            facing = place.Facing;
        }

        if (!TryFindRespawnTile(context, world, handle, map, tile, out tile))
        {
            DeferRespawn(world, handle, spawn);
            return;
        }

        if (IsCrossZoneRespawn(context, position.Map, map))
        {
            RequestRespawnTransfer(context, world, handle, map, tile);
            return;
        }

        var vitals = world.Read<VitalPools>(handle);
        using (var write = world.Write<VitalPools>(handle))
        {
            write.Value = vitals with { Hp = vitals.MaxHp, Mp = vitals.MaxMp };
        }

        RefillDeadlyPools(context, world, handle);

        if (world.Has<AttackState>(handle))
        {
            using var write = world.Write<AttackState>(handle);
            write.Value = write.Value with
            {
                FightUntilTick = 0,
                AggressionTick = 0,
                ProtectedUntilTick = FightRules.ProtectionEnd(context.Content.Rules.FairPlay, context.Tick),
            };
        }

        var respawned = new Position(map, tile.ToWorldCenter(), facing);
        using (var write = world.Write<Position>(handle))
        {
            write.Value = respawned;
        }

        SpatialIndexSync.Reconcile(world, context.Spatial, handle, position, respawned);

        if (world.Has<MovementState>(handle))
        {
            var movement = world.Read<MovementState>(handle);
            using var write = world.Write<MovementState>(handle);
            write.Value = new MovementState(0, MovementMode.Walk, movement.SpeedUnitsPerTick, Moving: false);
        }

        if (world.Has<PathFollow>(handle))
        {
            using var write = world.Write<PathFollow>(handle);
            write.Value = PathFollow.Empty;
        }

        var structural = context.Structural;
        structural?.RemoveComponent(new RemoveComponentCommand(handle, world.Components.Get<Spawn>().Id));

        var events = context.Events;
        if (events is null)
        {
            return;
        }

        if (position.Map != map)
        {
            events.Emit(new EntityWarpedEvent(handle, position.Map, map, tile, context.Tick.Tick));
        }

        events.Emit(new EntityRespawnedEvent(handle, tile, context.Tick.Tick));
        ImpactCues.Appeared(context, world, handle);
    }

    /// <summary>Computes a respawn tick from a delay in seconds, never scheduling it for the death tick.</summary>
    internal static long RespawnTick(long tick, int seconds, int hertz)
    {
        var delay = (long)Math.Max(seconds, 0) * hertz;
        return DelayTicks(tick, delay);
    }

    /// <summary>
    /// Cancels a pending transfer only when it names this player's recorded return place, which
    /// is the shape <see cref="RequestRespawnTransfer"/> writes.
    /// </summary>
    private static void CancelRespawnTransfer(in SystemContext context, World world, EntityHandle handle)
    {
        if (!world.Has<ZoneTransfer>(handle) || !world.Has<PlayerProfile>(handle))
        {
            return;
        }

        var transfer = world.Read<ZoneTransfer>(handle);
        if (!transfer.HasTarget)
        {
            return;
        }

        if (!context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(handle).Class, out var definition))
        {
            return;
        }

        var ledger = world.Read<Spawn>(handle);
        var place = DeathPenalty.RecordedPlace(context.Content.Maps, definition, ledger.SpawnMap, ledger.SpawnTile);
        if (
            place.Map != transfer.TargetMap
            || !IsRespawnTile(place.Position, transfer.TargetPosition)
            || !context.Content.Maps.TryGet(transfer.TargetMap, out var targetMap)
            || targetMap.Definition.Zone != transfer.TargetZone
        )
        {
            return;
        }

        using var clear = world.Write<ZoneTransfer>(handle);
        clear.Value = default;
    }

    /// <summary>Whether a respawn tile is the preferred start or one of its cardinal neighbours.</summary>
    private static bool IsRespawnTile(TilePosition start, TilePosition tile)
    {
        if (tile == start)
        {
            return true;
        }

        var dx = (long)tile.X - start.X;
        var dy = (long)tile.Y - start.Y;
        return (dx == 0 && (dy == 1 || dy == -1)) || (dy == 0 && (dx == 1 || dx == -1));
    }

    /// <summary>Fills every pool whose emptiness kills, so a respawned player is not left at zero for good.</summary>
    private static void RefillDeadlyPools(in SystemContext context, World world, EntityHandle handle)
    {
        if (!world.Has<CustomVitals>(handle))
        {
            return;
        }

        var pools = world.Read<CustomVitals>(handle);
        var all = context.Content.Definitions.Vitals.All;
        for (var index = 0; index < all.Length && index < CustomVitals.Capacity; index++)
        {
            if (all[index].AtZero == VitalZeroBehaviour.Die)
            {
                pools = pools.With(index, pools.Maximum(index), pools.Maximum(index));
            }
        }

        if (!pools.Equals(world.Read<CustomVitals>(handle)))
        {
            using var write = world.Write<CustomVitals>(handle);
            write.Value = pools;
        }
    }

    /// <summary>Whether the respawn target map belongs to a different zone than the corpse's map.</summary>
    private static bool IsCrossZoneRespawn(in SystemContext context, MapId fromMap, MapId toMap)
    {
        if (fromMap == toMap)
        {
            return false;
        }

        if (
            !context.Content.Maps.TryGet(fromMap, out var source) || !context.Content.Maps.TryGet(toMap, out var target)
        )
        {
            return false;
        }

        return !source.Definition.SharesZoneWith(target.Definition);
    }

    /// <summary>
    /// Requests the host move a dead player to the map of its respawn zone, without moving it inside this
    /// zone's world. The target zone's death system completes the respawn when the character arrives.
    /// </summary>
    private static void RequestRespawnTransfer(
        in SystemContext context,
        World world,
        EntityHandle handle,
        MapId map,
        TilePosition tile
    )
    {
        if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
        {
            return;
        }

        if (!context.Content.Maps.TryGet(map, out var target))
        {
            return;
        }

        var transfer = new ZoneTransfer(target.Definition.Zone, map, tile, TransferState.Requested);
        if (world.Has<ZoneTransfer>(handle))
        {
            using var write = world.Write<ZoneTransfer>(handle);
            write.Value = transfer;
            return;
        }

        context.Structural?.AddComponent(new AddComponentCommand<ZoneTransfer>(handle, transfer));
    }

    /// <summary>Finds a free respawn tile: the preferred one, then the fixed cardinal neighbours.</summary>
    private bool TryFindRespawnTile(
        in SystemContext context,
        World world,
        EntityHandle handle,
        MapId map,
        TilePosition preferred,
        out TilePosition tile
    )
    {
        var collision = GetCollision(context);

        if (!collision.IsBlocked(map, preferred, handle) && !IsBlockedByEvent(context, world, handle, map, preferred))
        {
            tile = preferred;
            return true;
        }

        for (var index = 0; index < 4; index++)
        {
            var delta = CardinalAt(index).Delta();
            var x = (long)preferred.X + delta.X;
            var y = (long)preferred.Y + delta.Y;

            if (x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue)
            {
                continue;
            }

            var candidate = new TilePosition((int)x, (int)y);
            if (
                !collision.IsBlocked(map, candidate, handle)
                && !IsBlockedByEvent(context, world, handle, map, candidate)
            )
            {
                tile = candidate;
                return true;
            }
        }

        tile = preferred;
        return false;
    }

    private static bool IsBlockedByEvent(
        in SystemContext context,
        World world,
        EntityHandle handle,
        MapId map,
        TilePosition tile
    )
    {
        if (
            !world.Components.TryGet<EventViews>(out _)
            || !world.Has<EventViews>(handle)
            || !context.Content.Maps.TryGet(map, out var content)
        )
        {
            return false;
        }

        var views = world.Read<EventViews>(handle);
        if (views.Map != map)
        {
            return false;
        }

        for (var index = 0; index < views.Count; index++)
        {
            var seen = views[index];
            if (seen.Placement >= content.Definition.Events.Length)
            {
                continue;
            }

            var placement = content.Definition.Events[seen.Placement];
            if (
                tile.X >= placement.Position.X
                && tile.X < placement.Position.X + placement.Width
                && tile.Y >= placement.Position.Y
                && tile.Y < placement.Position.Y + placement.Height
                && context.Content.Definitions.Events.TryGet(placement.Event, out var definition)
                && seen.Page < definition.Pages.Length
                && definition.Pages[seen.Page].Blocks
            )
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets the cardinal direction at a fixed index: up, right, down, left.</summary>
    private static Direction CardinalAt(int index) =>
        index switch
        {
            0 => Direction.Up,
            1 => Direction.Right,
            2 => Direction.Down,
            _ => Direction.Left,
        };

    /// <summary>Keeps the death ledger and retries the respawn on the next tick.</summary>
    private static void DeferRespawn(World world, EntityHandle handle, in Spawn spawn)
    {
        if (!world.Has<Spawn>(handle))
        {
            return;
        }

        var next = spawn.RespawnAtTick == long.MaxValue ? long.MaxValue : spawn.RespawnAtTick + 1;
        using var write = world.Write<Spawn>(handle);
        write.Value = spawn with { RespawnAtTick = next };
    }

    /// <summary>Gets the collision view for the pinned content snapshot, rebuilding it only when the inputs change.</summary>
    private MapCatalogCollision GetCollision(in SystemContext context)
    {
        if (
            _collision is null
            || !ReferenceEquals(_collisionContent, context.Content)
            || !ReferenceEquals(_collisionSpatial, context.Spatial)
        )
        {
            _collisionContent = context.Content;
            _collisionSpatial = context.Spatial;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        return _collision;
    }

    /// <summary>Adds a tick delay without overflowing or scheduling the transition in the current tick.</summary>
    private static long DelayTicks(long tick, long delay)
    {
        var at = tick > long.MaxValue - delay ? long.MaxValue : tick + delay;
        return at <= tick ? tick + 1 : at;
    }
}
