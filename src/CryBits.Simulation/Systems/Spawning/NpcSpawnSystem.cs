using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Steps;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using CombatComponent = CryBits.Simulation.Contracts.Components.Combat;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using SpawnComponent = CryBits.Simulation.Contracts.Components.Spawn;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Spawning;

/// <summary>
/// Materializes the authored NPC placements of a zone's maps exactly once each.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.GlobalDomain"/> and walks the immutable map catalog in
/// ascending map identity and placement order. Maps authored for another zone are skipped: one zone's
/// graph must never materialize another zone's NPCs. A placement whose NPC already exists in the zone is
/// skipped; existence is keyed by the spawn map and the map-local placement index, not by the NPC's
/// current position, so a warped NPC does not get a duplicate. A placement whose tile is statically
/// blocked or dynamically occupied is deferred to the next tick, so a spawn never stacks two collidable
/// entities on one tile.
/// </para>
/// <para>
/// An initial spawn is a structural operation, but the entity needs eight components before any other
/// system may see it. The structural command buffer only carries an <c>AddComponent</c> for a handle that
/// already exists, so a spawner that deferred the create to the phase boundary could not attach the
/// components that make the entity an NPC. The system therefore creates the complete entity through the
/// world's structural create/add API at one call site, outside any query, and indexes it immediately. The
/// identity is derived deterministically from <c>(WorldSeed, ZoneId, Tick, map ordinal, placement index)</c>
/// so a replay creates the same key; a respawn restores the same entity and never mints a new one.
/// </para>
/// <para>
/// The placement respawn override (ADR-026) is resolved here and stored in
/// <see cref="SpawnComponent.RespawnSeconds"/>, so the death system schedules the placement's delay rather
/// than the definition's. <see cref="NpcRespawnSystem"/> re-resolves the override defensively when it
/// restores the NPC.
/// </para>
/// <para>
/// The system is ordered after the ground-item system because both stage <see cref="Position"/> writes in
/// this phase; that explicit edge is what keeps the plan free of an ambiguous writer rather than a
/// declaration-order accident.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.GlobalDomain,
    Reads = [typeof(NpcState), typeof(Position), typeof(SpawnComponent)],
    Writes = [
        typeof(Position),
        typeof(MovementComponent),
        typeof(VitalsComponent),
        typeof(NpcState),
        typeof(Aggro),
        typeof(CombatComponent),
        typeof(PathFollow),
        typeof(SpawnComponent),
    ],
    After = [typeof(CryBits.Simulation.Systems.GroundItems.GroundItemSystem)],
    Cadence = 1)]
public sealed class NpcSpawnSystem : ISystem
{
    private const int SpawnIndexStride = 65536;

    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;
    private ZoneSpatialIndex? _collisionSpatial;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var collision = GetCollision(context);
        var maps = context.Content.Maps.All;

        for (var mapOrdinal = 0; mapOrdinal < maps.Length; mapOrdinal++)
        {
            var map = maps[mapOrdinal];
            if (map.Definition.Zone != context.Random.Zone)
            {
                continue;
            }

            var placements = map.Definition.Npcs;

            for (var placementIndex = 0; placementIndex < placements.Length; placementIndex++)
            {
                var placement = placements[placementIndex];
                if (!context.Content.Definitions.Npcs.TryGet(placement.Npc, out var definition))
                {
                    continue;
                }

                if (Exists(world, map.Definition.Id, placement.Npc, placementIndex))
                {
                    continue;
                }

                if (collision.IsBlocked(map.Definition.Id, placement.Position, EntityHandle.None))
                {
                    continue;
                }

                Spawn(context, world, map.Definition.Id, placement.Position, placementIndex, definition, mapOrdinal);
            }
        }
    }

    /// <summary>Determines whether the placement already has a live NPC in the zone.</summary>
    /// <remarks>
    /// The check uses the spawn binding, not the current position: a warped NPC keeps
    /// <see cref="SpawnComponent.SpawnMap"/> and its map-local index, so it still owns the slot.
    /// </remarks>
    private static bool Exists(
        World world,
        MapId map,
        ContentId<NpcDefinition> definition,
        int placementIndex)
    {
        foreach (var handle in world.Query<NpcState, Position>())
        {
            var npc = world.Read<NpcState>(handle);
            if (npc.SpawnIndex != placementIndex || !npc.Definition.Equals(definition))
            {
                continue;
            }

            if (!world.Has<SpawnComponent>(handle))
            {
                continue;
            }

            var spawn = world.Read<SpawnComponent>(handle);
            var spawnMap = spawn.SpawnMap.IsEmpty ? world.Read<Position>(handle).Map : spawn.SpawnMap;
            if (spawnMap == map)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Creates the complete NPC at the placement tile and indexes it.</summary>
    private static void Spawn(
        in SystemContext context,
        World world,
        MapId map,
        TilePosition tile,
        int placementIndex,
        NpcDefinition definition,
        int mapOrdinal)
    {
        var key = DeterministicEntityKeys.ForNpcSlot(
            context.Tick.WorldSeed,
            context.Random.Zone,
            context.Tick.Tick,
            (mapOrdinal * SpawnIndexStride) + placementIndex);

        var handle = world.Create(key);
        var position = new Position(map, tile, MovementKernel.TileCenter(tile), Direction.Down);

        world.Add(handle, position);
        world.Add(
            handle,
            new MovementComponent(
                position.World,
                tile,
                Direction.Down,
                MovementMode.Walk,
                Math.Max(definition.MovementSpeed, 0),
                Moving: false));
        world.Add(
            handle,
            new VitalsComponent(
                definition.Vitals.Hp,
                definition.Vitals.Mp,
                definition.Vitals.MaxHp,
                definition.Vitals.MaxMp));
        world.Add(handle, new NpcState(definition.Id, EntityHandle.None, placementIndex, 0));
        world.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        world.Add(handle, new CombatComponent(EntityHandle.None, 0, context.Content.Rules.Combat.AttackCooldownTicks));
        world.Add(handle, PathFollow.Empty);
        world.Add(
            handle,
            new SpawnComponent(
                definition.Id,
                tile,
                ResolveRespawnSeconds(context, map, placementIndex, definition),
                0,
                map));

        context.Spatial.Add(handle, position, collidable: true);
    }

    /// <summary>Resolves the effective respawn delay, letting a placement override the definition.</summary>
    private static int ResolveRespawnSeconds(
        in SystemContext context,
        MapId map,
        int placementIndex,
        NpcDefinition definition)
    {
        if (context.Content.Maps.TryGet(map, out var content)
            && (uint)placementIndex < (uint)content.Definition.Npcs.Length)
        {
            return content.Definition.Npcs[placementIndex].ResolveRespawnSeconds(definition);
        }

        return definition.RespawnSeconds;
    }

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
                context.Content.Maps,
                new SpatialTileOccupancy(context.Spatial));
        }

        return _collision;
    }
}
