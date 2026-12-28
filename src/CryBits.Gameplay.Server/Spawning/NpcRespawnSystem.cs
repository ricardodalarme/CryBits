using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Contracts.Movement.Collision;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Gameplay.Server.Movement;

namespace CryBits.Gameplay.Server.Spawning;

/// <summary>
/// Restores a defeated non-player character at its spawn tile when its respawn tick arrives.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.PostSimulation"/> after <see cref="Death.DeathSystem"/>,
/// which owns the death transition and writes <see cref="NpcState.RespawnTick"/>. When that tick arrives,
/// the NPC is restored in place: vitals return to the definition pool, the position snaps to the spawn
/// tile, movement stops, and aggro, combat, path, and any pending transfer are cleared. The respawn tick
/// is reset to zero, which is the sentinel the death system checks, so the NPC can be defeated again and
/// schedule a fresh respawn.
/// </para>
/// <para>
/// Player entities are skipped explicitly: the shared <see cref="Spawn"/> is also the player
/// death ledger, and only <see cref="Death.DeathSystem"/> may consume it. An entity without
/// <see cref="NpcState"/> is never touched here.
/// </para>
/// <para>
/// A respawn never commits onto an occupied or statically blocked tile. The preferred map and tile come
/// from the spawn binding (<see cref="Spawn.SpawnMap"/> and
/// <see cref="Spawn.SpawnTile"/>), not from the corpse, so a cross-map death returns the NPC to
/// its authored spawn map. The tile is validated against the pinned map content and the zone spatial index
/// excluding the respawning entity; if it is unavailable, the fixed cardinal neighbours are tried in
/// order, and if none is free the respawn is deferred to the next tick without restoring vitals or moving
/// the corpse. The placement respawn override (ADR-026) is re-resolved here so a second death keeps the
/// placement's delay even when the spawn record was authored elsewhere.
/// </para>
/// <para>
/// The system draws no randomness, reads no wall clock, and reconciles <see cref="ZoneSpatialIndex"/>
/// after the restore so no occupancy entry is left on the death tile.
/// </para>
/// </remarks>
[System(
    Name = "rpg.npc_respawn",
    Phase = SystemPhase.PostSimulation,
    Reads = [
        typeof(NpcState),
        typeof(VitalPools),
        typeof(Position),
        typeof(Spawn),
        typeof(PlayerProfile),
        typeof(SummonState),
    ],
    Writes = [
        typeof(NpcState),
        typeof(VitalPools),
        typeof(Position),
        typeof(MovementState),
        typeof(PathFollow),
        typeof(Aggro),
        typeof(AttackState),
        typeof(ZoneTransfer),
        typeof(Spawn),
        typeof(NpcMind),
        typeof(Spellbook),
    ],
    RunsAfter = ["rpg.death"],
    Cadence = 1)]
public sealed class NpcRespawnSystem : ISystem
{
    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;
    private ZoneSpatialIndex? _collisionSpatial;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;

        foreach (var handle in world.Query<NpcState, VitalPools>())
        {
            if (world.Has<PlayerProfile>(handle)
                || (world.Components.TryGet<SummonState>(out _) && world.Has<SummonState>(handle)))
            {
                continue;
            }

            var npc = world.Read<NpcState>(handle);
            if (npc.RespawnTick == 0 || npc.RespawnTick > context.Tick.Tick.Value)
            {
                continue;
            }

            var position = world.Read<Position>(handle);
            var spawn = world.Has<Spawn>(handle)
                ? world.Read<Spawn>(handle)
                : default;

            var preferred = world.Has<Spawn>(handle) ? spawn.SpawnTile : position.Tile;
            var spawnMap = world.Has<Spawn>(handle) && !spawn.SpawnMap.IsEmpty
                ? spawn.SpawnMap
                : position.Map;
            if (world.Has<Spawn>(handle) && Placement(context, spawnMap, npc) is { Radius: > 0 } area)
            {
                if (NpcKit.AreaTile(
                        context, GetCollision(context), spawnMap, area, handle, (ulong)(uint)handle.Index)
                    is not { } chosen)
                {
                    Defer(world, handle, npc, context.Tick.Tick.Value);
                    continue;
                }

                preferred = chosen;
            }

            if (!TryFindRespawnTile(context, world, handle, spawnMap, preferred, out var tile))
            {
                Defer(world, handle, npc, context.Tick.Tick.Value);
                continue;
            }

            Respawn(context, world, handle, npc, spawn, position, spawnMap, tile);
        }
    }

    /// <summary>Restores the NPC at a free tile and clears every transient death and combat component.</summary>
    private static void Respawn(
        in SystemContext context,
        World world,
        EntityHandle handle,
        in NpcState npc,
        in Spawn spawn,
        in Position position,
        MapId spawnMap,
        TilePosition tile)
    {
        // The placement decides again which kind appears, and the kind which version.
        var night = context.Content.Rules.Clock.IsNight(WorldTime.Minute(context));
        var kind = !world.Has<Spawn>(handle)
            ? npc.Definition
            : Placement(context, spawnMap, npc) is { } placement
              && NpcKit.Choose(context, placement, night, (ulong)(uint)handle.Index) is { } chosen
                ? chosen.Id
                : spawn.Definition;
        var appearing = context.Content.Definitions.Npcs.TryGet(kind, out var placed)
            ? NpcKit.Pick(context, placed, (ulong)(uint)handle.Index)
            : null;
        var next = appearing is null ? npc : npc with { Definition = appearing.Id };

        var vitals = world.Read<VitalPools>(handle);
        var restoredVitals = RestoreVitals(context, next, vitals);

        using (var write = world.Write<VitalPools>(handle))
        {
            write.Value = restoredVitals;
        }

        var restored = new Position(spawnMap, tile.ToWorldCenter(), position.Facing);
        using (var write = world.Write<Position>(handle))
        {
            write.Value = restored;
        }

        SpatialIndexSync.Reconcile(world, context.Spatial, handle, position, restored);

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

        if (world.Has<Aggro>(handle))
        {
            using var write = world.Write<Aggro>(handle);
            write.Value = new Aggro(EntityHandle.None, 0, 0);
        }

        if (world.Has<AttackState>(handle))
        {
            using var write = world.Write<AttackState>(handle);
            write.Value = new AttackState(EntityHandle.None, 0, 0);
        }

        if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
        {
            using var write = world.Write<ZoneTransfer>(handle);
            write.Value = default;
        }

        if (world.Has<Spawn>(handle))
        {
            var resolved = ResolveRespawnSeconds(context, npc with { Definition = kind }, spawn, spawnMap);
            using var write = world.Write<Spawn>(handle);
            write.Value = spawn with
            {
                Definition = kind,
                RespawnSeconds = resolved,
                SpawnMap = spawnMap,
                SpawnTile = Placement(context, spawnMap, npc) is { Radius: > 0 } ? tile : spawn.SpawnTile,
            };
        }

        using (var write = world.Write<NpcState>(handle))
        {
            write.Value = next with { Target = EntityHandle.None, RespawnTick = 0 };
        }

        if (world.Has<NpcMind>(handle))
        {
            using var write = world.Write<NpcMind>(handle);
            write.Value = NpcMind.Empty;
        }

        if (appearing is not null && world.Has<Spellbook>(handle))
        {
            using var write = world.Write<Spellbook>(handle);
            write.Value = NpcKit.Book(appearing);
        }

        if (appearing is not null && world.Has<MovementState>(handle))
        {
            using var write = world.Write<MovementState>(handle);
            write.Value = write.Value with { SpeedUnitsPerTick = Math.Max(appearing.MovementSpeed, 0) };
        }

        var events = context.Events;
        if (events is not null)
        {
            events.Emit(new EntityRespawnedEvent(handle, tile, context.Tick.Tick));
            ImpactCues.Appeared(context, world, handle);
        }
    }

    /// <summary>Resolves the full vital pool of the definition, keeping the current pool when it is unknown.</summary>
    private static VitalPools RestoreVitals(
        in SystemContext context,
        in NpcState npc,
        in VitalPools current)
    {
        if (!context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition))
        {
            return current with { Hp = current.MaxHp, Mp = current.MaxMp };
        }

        return new VitalPools(
            definition.Vitals.Hp,
            definition.Vitals.Mp,
            definition.Vitals.MaxHp,
            definition.Vitals.MaxMp);
    }

    /// <summary>Re-resolves the placement respawn override against the pinned map content.</summary>
    private static int ResolveRespawnSeconds(
        in SystemContext context,
        in NpcState npc,
        in Spawn spawn,
        MapId map)
    {
        if (Placement(context, map, npc) is { } placement
            && context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition)
            && placement.Includes(npc.Definition))
        {
            return placement.RespawnSeconds >= 0 ? placement.RespawnSeconds : definition.RespawnSeconds;
        }

        return spawn.RespawnSeconds;
    }

    private static NpcPlacement? Placement(in SystemContext context, MapId map, in NpcState npc)
    {
        if (npc.SpawnIndex < 0 || !context.Content.Maps.TryGet(map, out var content))
        {
            return null;
        }

        var index = NpcKit.PlacementOf(npc.SpawnIndex);
        var placements = content.Definition.Npcs;
        return index < placements.Length ? placements[index] : null;
    }

    /// <summary>Finds a free respawn tile: the preferred one, then the fixed cardinal neighbours.</summary>
    private bool TryFindRespawnTile(
        in SystemContext context,
        World world,
        EntityHandle handle,
        MapId map,
        TilePosition preferred,
        out TilePosition tile)
    {
        var collision = GetCollision(context);

        if (!collision.IsBlocked(map, preferred, handle))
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
            if (!collision.IsBlocked(map, candidate, handle))
            {
                tile = candidate;
                return true;
            }
        }

        tile = preferred;
        return false;
    }

    /// <summary>Keeps the respawn ledger and retries on the next tick.</summary>
    private static void Defer(World world, EntityHandle handle, in NpcState npc, long tick)
    {
        var next = tick == long.MaxValue ? long.MaxValue : tick + 1;
        if (npc.RespawnTick >= next)
        {
            return;
        }

        using var write = world.Write<NpcState>(handle);
        write.Value = npc with { RespawnTick = next };
    }

    /// <summary>Gets the cardinal direction at a fixed index: up, right, down, left.</summary>
    private static Direction CardinalAt(int index) => index switch
    {
        0 => Direction.Up,
        1 => Direction.Right,
        2 => Direction.Down,
        _ => Direction.Left,
    };

    /// <summary>Gets the collision view for the pinned content snapshot, rebuilding it only when inputs change.</summary>
    private MapCatalogCollision GetCollision(in SystemContext context)
    {
        if (_collision is null
            || !ReferenceEquals(_collisionContent, context.Content)
            || !ReferenceEquals(_collisionSpatial, context.Spatial))
        {
            _collisionContent = context.Content;
            _collisionSpatial = context.Spatial;
            _collision = new MapCatalogCollision(
                context.Content.Maps);
        }

        return _collision;
    }
}
