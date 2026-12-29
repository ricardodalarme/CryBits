using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Spawning;

/// <summary>
/// Materializes the authored NPC placements of a zone's maps exactly once each.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.GlobalDomain"/> and walks the immutable map catalog in
/// ascending map identity and placement order when its content changes. Maps authored for another zone are
/// skipped: one zone's graph must never materialize another zone's NPCs. A placement whose NPC already
/// exists in the zone is skipped; existence is keyed by the spawn map and the map-local placement index,
/// not by the NPC's current position, so a warped NPC does not get a duplicate. A placement whose tile is
/// statically blocked or dynamically occupied is deferred to the next tick, so a spawn never stacks two
/// collidable entities on one tile.
/// </para>
/// <para>
/// The system keeps an index from placement to live entity, so a spawned placement is never searched for
/// again and each tick only examines the placements that are due: the ones that never spawned, are waiting
/// on a blocked tile, or lost their entity. The index is seeded once from any matching entity already in
/// the zone and validates every bound owner each tick: the entity must still be alive and still carry
/// <see cref="NpcState"/> and <see cref="Spawn"/>. Validating the bound owners costs O(bound)
/// and does not rely on transient change records, so a destruction or component removal that happens
/// after this system runs in the tick, or a change set cleared at tick end, still frees the placement on
/// the next tick. A placement has at most one owner; when seeding finds duplicate matching entities, the
/// first in ascending handle order keeps the placement.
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
/// <see cref="Spawn.RespawnSeconds"/>, so the death system schedules the placement's delay rather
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
    Name = "rpg.npc_spawn",
    Phase = SystemPhase.GlobalDomain,
    Reads = [typeof(NpcState), typeof(Position), typeof(Spawn)],
    Writes = [
        typeof(NpcMind),
        typeof(Position),
        typeof(MovementState),
        typeof(VitalPools),
        typeof(NpcState),
        typeof(Aggro),
        typeof(AttackState),
        typeof(PathFollow),
        typeof(Spellbook),
        typeof(Casting),
        typeof(Spawn),
        typeof(PlayerProfile),
    ],
    RunsAfter = ["rpg.ground_items"],
    Cadence = 1
)]
public sealed class NpcSpawnSystem : ISystem
{
    // The most NPCs events can have brought to one zone at once.
    private const int MaxBrought = 64;

    private readonly List<PlacementEntry> _entries = [];
    private readonly List<int> _timed = [];
    private readonly List<EntityHandle> _entryOwners = [];
    private readonly Dictionary<(MapId Map, int PlacementIndex), int> _slots = [];
    private readonly Dictionary<EntityHandle, int> _owners = [];
    private readonly ZoneCopy? _copy;
    private int _answered;
    private readonly List<(EntityHandle Caller, BehaviorRule Rule)> _calls = [];
    private readonly HashSet<ContentId<NpcDefinition>> _called = [];
    private readonly List<EntityHandle> _leaving = [];

    /// <summary>Creates the system of one zone.</summary>
    /// <param name="copy">The map the zone is a copy of, or <see langword="null"/> for a shared zone.</param>
    /// <param name="stage">Where events leave what they ask of this system, when the zone runs events.</param>
    public NpcSpawnSystem(ZoneCopy? copy = null, EventStage? stage = null)
    {
        _copy = copy;
        _stage = stage;
    }

    // Who events brought, and which event copy and kind each counts for.
    private readonly Dictionary<EntityHandle, (Guid Placement, ContentId<NpcDefinition> Kind)> _brought = [];
    private readonly EventStage? _stage;
    private readonly SortedSet<int> _pending = [];
    private readonly List<int> _due = [];
    private readonly List<EntityHandle> _stale = [];

    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;
    private ZoneSpatialIndex? _collisionSpatial;
    private ContentSnapshot? _preparedContent;
    private World? _preparedWorld;

    /// <summary>Gets the number of placements the last tick examined because they were due.</summary>
    /// <remarks>
    /// A placement is due when it has no live NPC bound to it, either because it never spawned or because
    /// its tile is still blocked. A bound placement is skipped without searching the entity table, so the
    /// count stays at zero once every due placement has spawned.
    /// </remarks>
    public int LastDuePlacementCount { get; private set; }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        Prepare(context, world);
        ReleaseUnbound(world);
        var night = context.Content.Rules.Clock.IsNight(WorldTime.Minute(context));
        SendHome(context, world, night);
        Summon(context, world);
        Bring(context, world);

        LastDuePlacementCount = 0;
        if (_pending.Count == 0)
        {
            return;
        }

        var collision = GetCollision(context);
        _due.Clear();
        foreach (var index in _pending)
        {
            _due.Add(index);
        }

        _pending.Clear();
        for (var index = 0; index < _due.Count; index++)
        {
            var entryIndex = _due[index];
            var entry = _entries[entryIndex];
            if (
                !entry.Placement.Keeps(entry.Slot, night)
                || NpcKit.Choose(context, entry.Placement, night, (uint)entryIndex) is not { } kind
            )
            {
                _pending.Add(entryIndex);
                continue;
            }

            LastDuePlacementCount++;

            if (
                NpcKit.AreaTile(context, collision, entry.Map, entry.Placement, EntityHandle.None, (uint)entryIndex)
                    is not { } tile
                || collision.IsBlocked(entry.Map, tile, EntityHandle.None)
            )
            {
                _pending.Add(entryIndex);
                continue;
            }

            Spawn(context, world, entryIndex, entry, kind, tile);
        }

        _due.Clear();
    }

    /// <summary>Builds the placement table and seeds its index from matching live entities.</summary>
    // Removes those whose time is over. One who is fighting stays until the fight ends.
    private void SendHome(in SystemContext context, World world, bool night)
    {
        for (var index = 0; index < _timed.Count; index++)
        {
            var entryIndex = _timed[index];
            var handle = _entryOwners[entryIndex];
            var entry = _entries[entryIndex];
            if (
                handle.IsNone
                || (
                    entry.Placement.Keeps(entry.Slot, night)
                    && (
                        !context.Content.Definitions.Npcs.TryGet(world.Read<Spawn>(handle).Definition, out var kind)
                        || NpcKit.IsAbout(context, kind, night)
                    )
                )
            )
            {
                continue;
            }

            if (world.Has<Aggro>(handle) && !world.Read<Aggro>(handle).Target.IsNone)
            {
                continue;
            }

            if (world.Has<Position>(handle))
            {
                var position = world.Read<Position>(handle);
                if (SpatialIndexSync.IsIndexed(context.Spatial, handle, position.Map, position.Tile))
                {
                    context.Spatial.Remove(handle);
                }
            }

            Release(handle);
            if (context.Structural is { } structural)
            {
                structural.Destroy(new DestroyEntityCommand(handle));
            }
            else
            {
                _ = world.Destroy(handle);
            }
        }
    }

    private void Prepare(in SystemContext context, World world)
    {
        if (ReferenceEquals(_preparedContent, context.Content) && ReferenceEquals(_preparedWorld, world))
        {
            return;
        }

        if (!ReferenceEquals(_preparedWorld, world))
        {
            _brought.Clear();
        }

        _preparedContent = context.Content;
        _preparedWorld = world;
        _entries.Clear();
        _entryOwners.Clear();
        _slots.Clear();
        _owners.Clear();
        _pending.Clear();
        _due.Clear();
        _stale.Clear();
        _timed.Clear();

        var maps = context.Content.Maps.All;
        for (var mapOrdinal = 0; mapOrdinal < maps.Length; mapOrdinal++)
        {
            var map = maps[mapOrdinal];
            var runsHere = _copy is null
                ? map.Definition.Zone == context.Random.Zone && map.Definition.Copy.IsShared
                : map.Definition.Id == _copy.Map;
            if (!runsHere)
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

                var npcs = context.Content.Definitions.Npcs;
                var timed =
                    definition.Appears != NpcPresence.Always
                    || (placement.NightCount ?? placement.Count) != placement.Count
                    || placement.Others.Any(other =>
                        npcs.TryGet(other.Npc, out var kind) && kind.Appears != NpcPresence.Always
                    );
                for (var slot = 0; slot < Math.Min(placement.Slots, NpcPlacement.MaxCount); slot++)
                {
                    var entryIndex = _entries.Count;
                    _entries.Add(new PlacementEntry(map.Definition.Id, mapOrdinal, placementIndex, slot, placement));
                    _entryOwners.Add(EntityHandle.None);
                    _slots[(map.Definition.Id, NpcKit.SpawnIndex(placementIndex, slot))] = entryIndex;
                    _pending.Add(entryIndex);
                    if (timed)
                    {
                        _timed.Add(entryIndex);
                    }
                }
            }
        }

        foreach (var handle in world.Query<NpcState, Position>())
        {
            if (!world.Has<Spawn>(handle))
            {
                continue;
            }

            var npc = world.Read<NpcState>(handle);
            var spawn = world.Read<Spawn>(handle);
            var spawnMap = spawn.SpawnMap.IsEmpty ? world.Read<Position>(handle).Map : spawn.SpawnMap;
            if (!_slots.TryGetValue((spawnMap, npc.SpawnIndex), out var entryIndex))
            {
                continue;
            }

            // The placement's kind, which a rare version keeps.
            if (!_entries[entryIndex].Placement.Includes(spawn.Definition))
            {
                continue;
            }

            Bind(entryIndex, handle);
        }
    }

    /// <summary>Releases placements whose indexed entity was destroyed or lost its NPC binding.</summary>
    /// <remarks>
    /// The check validates the bound owners instead of reading the change set, because the change set is
    /// cleared at tick end and later systems may destroy or strip the entity after this system has run.
    /// </remarks>
    private void ReleaseUnbound(World world)
    {
        if (_owners.Count == 0)
        {
            return;
        }

        _stale.Clear();
        foreach (var pair in _owners)
        {
            var handle = pair.Key;
            if (!world.Entities.IsAlive(handle) || !world.Has<NpcState>(handle) || !world.Has<Spawn>(handle))
            {
                _stale.Add(handle);
            }
        }

        for (var index = 0; index < _stale.Count; index++)
        {
            Release(_stale[index]);
        }

        _stale.Clear();
    }

    /// <summary>Records that a placement now owns a live entity.</summary>
    /// <remarks>
    /// A placement has one owner. The first bound handle wins deterministically, so duplicate matching
    /// entities cannot both own the placement and later free it twice. A handle already bound elsewhere is
    /// released from its previous placement first, keeping both directions of the index consistent.
    /// </remarks>
    private void Bind(int entryIndex, EntityHandle handle)
    {
        var current = _entryOwners[entryIndex];
        if (!current.IsNone)
        {
            if (current != handle)
            {
                return;
            }

            _pending.Remove(entryIndex);
            return;
        }

        if (_owners.Remove(handle, out var previousEntry) && previousEntry != entryIndex)
        {
            if (_entryOwners[previousEntry] == handle)
            {
                _entryOwners[previousEntry] = EntityHandle.None;
                _pending.Add(previousEntry);
            }
        }

        _entryOwners[entryIndex] = handle;
        _owners[handle] = entryIndex;
        _pending.Remove(entryIndex);
    }

    /// <summary>Releases the placement bound to an entity handle, if any.</summary>
    private void Release(EntityHandle handle)
    {
        if (!_owners.Remove(handle, out var entryIndex))
        {
            return;
        }

        if (_entryOwners[entryIndex] == handle)
        {
            _entryOwners[entryIndex] = EntityHandle.None;
            _pending.Add(entryIndex);
        }
    }

    /// <summary>Creates the complete NPC at the placement tile and indexes it.</summary>
    private void Spawn(
        in SystemContext context,
        World world,
        int entryIndex,
        in PlacementEntry entry,
        NpcDefinition kind,
        TilePosition tile
    )
    {
        var key = DeterministicEntityKeys.ForPlacedNpc(
            context.Tick.WorldSeed,
            context.Random.Zone,
            context.Tick.Tick,
            entry.MapOrdinal,
            entry.PlacementIndex,
            entry.Slot
        );

        var definition = NpcKit.Pick(context, kind, (uint)entryIndex);
        var handle = world.Create(key);
        var exact = tile == entry.Placement.Position ? entry.Placement.World : null;
        var position = new Position(entry.Map, exact ?? tile.ToWorldCenter(), Direction.Down);

        // A later appearance may be the other version, so the parts for casting are there from the start.
        Equip(
            context,
            world,
            handle,
            definition,
            position,
            NpcKit.SpawnIndex(entry.PlacementIndex, entry.Slot),
            NpcMind.Empty,
            NpcKit.AnyCasts(context, entry.Placement)
        );

        world.Add(
            handle,
            new Spawn(
                kind.Id,
                tile,
                entry.Placement.RespawnSeconds >= 0 ? entry.Placement.RespawnSeconds : kind.RespawnSeconds,
                0,
                entry.Map
            )
        );

        context.Spatial.Add(handle, position, collidable: false);
        Bind(entryIndex, handle);
    }

    private static void Equip(
        in SystemContext context,
        World world,
        EntityHandle handle,
        NpcDefinition definition,
        in Position position,
        int spawnIndex,
        in NpcMind mind,
        bool casts
    )
    {
        world.Add(handle, position);
        world.Add(
            handle,
            new MovementState(0, MovementMode.Walk, Math.Max(definition.MovementSpeed, 0), Moving: false)
        );
        world.Add(
            handle,
            new VitalPools(definition.Vitals.Hp, definition.Vitals.Mp, definition.Vitals.MaxHp, definition.Vitals.MaxMp)
        );
        world.Add(handle, new NpcState(definition.Id, EntityHandle.None, spawnIndex, 0));
        world.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        world.Add(handle, new AttackState(EntityHandle.None, 0, context.Content.Rules.Combat.AttackCycleTicks));
        world.Add(handle, PathFollow.Empty);
        world.Add(handle, mind);
        if (casts)
        {
            world.Add(handle, NpcKit.Book(definition));
            world.Add(handle, Casting.Empty);
        }
    }

    /// <summary>
    /// Brings the helpers of the summon rules the brain used this tick, and removes helpers that are dead or
    /// whose callers no longer fight.
    /// </summary>
    private void Summon(in SystemContext context, World world)
    {
        _calls.Clear();
        _called.Clear();
        _leaving.Clear();
        var helpers = false;

        foreach (var handle in world.Query<NpcState, Position>())
        {
            var npc = world.Read<NpcState>(handle);
            helpers |= npc.SpawnIndex == NpcKit.HelperSpawnIndex;
            if (
                npc.RespawnTick != 0
                || !world.Has<NpcMind>(handle)
                || (npc.Target.IsNone && Foe(world.Read<NpcMind>(handle)).IsNone)
                || !context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition)
            )
            {
                continue;
            }

            var rules = definition.Rules;
            for (var index = 0; index < rules.Length && index < BehaviorRule.MaxRules; index++)
            {
                if (rules[index] is not { Do: BehaviorDo.Summon, Npc: { } kind } rule)
                {
                    continue;
                }

                _ = _called.Add(kind);
                if (world.Read<NpcMind>(handle).ReadyAt(index) == NpcKit.RestUntil(context, rule))
                {
                    _calls.Add((handle, rule));
                }
            }
        }

        if (helpers)
        {
            foreach (var handle in world.Query<NpcState, Position>())
            {
                var npc = world.Read<NpcState>(handle);
                if (
                    npc.SpawnIndex == NpcKit.HelperSpawnIndex
                    && (npc.RespawnTick != 0 || !_called.Contains(npc.Definition))
                )
                {
                    _leaving.Add(handle);
                }
            }
        }

        foreach (var handle in _leaving)
        {
            var position = world.Read<Position>(handle);
            if (SpatialIndexSync.IsIndexed(context.Spatial, handle, position.Map, position.Tile))
            {
                context.Spatial.Remove(handle);
            }

            context.Structural?.Destroy(new DestroyEntityCommand(handle));
        }

        // One count for the whole tick: two rules of one caller must not give two helpers the same key.
        _answered = 0;
        foreach (var (caller, rule) in _calls)
        {
            Answer(context, world, caller, rule);
        }
    }

    private void Answer(in SystemContext context, World world, EntityHandle caller, BehaviorRule rule)
    {
        if (!context.Content.Definitions.Npcs.TryGet(rule.Npc!.Value, out var definition))
        {
            return;
        }

        var from = world.Read<Position>(caller);
        var foe = world.Read<NpcState>(caller).Target;
        foe = foe.IsNone ? Foe(world.Read<NpcMind>(caller)) : foe;
        var missing = Math.Min(rule.Amount, BehaviorRule.MaxSummons) - NpcKit.Helpers(world, definition.Id, from.Map);
        var collision = GetCollision(context);
        var made = 0;

        for (var ring = 1; ring <= 3 && made < missing; ring++)
        {
            for (var y = -ring; y <= ring && made < missing; y++)
            {
                for (var x = -ring; x <= ring && made < missing; x++)
                {
                    var tile = new TilePosition(from.Tile.X + x, from.Tile.Y + y);
                    if (
                        Math.Max(Math.Abs(x), Math.Abs(y)) != ring
                        || collision.IsBlocked(from.Map, tile, EntityHandle.None)
                    )
                    {
                        continue;
                    }

                    // The caller's handle and the tick's count tell apart the helpers of one tick.
                    var key = DeterministicEntityKeys.ForPlacedNpc(
                        context.Tick.WorldSeed,
                        context.Random.Zone,
                        context.Tick.Tick,
                        int.MaxValue >> 16,
                        unchecked((int)caller.Index),
                        _answered++
                    );
                    var handle = world.Create(key);
                    var position = new Position(from.Map, tile.ToWorldCenter(), Direction.Down);
                    var mind = foe.IsNone ? NpcMind.Empty : NpcMind.Empty.Angered(foe, 0);
                    Equip(
                        context,
                        world,
                        handle,
                        definition,
                        position,
                        NpcKit.HelperSpawnIndex,
                        mind,
                        NpcKit.Casts(definition)
                    );
                    context.Spatial.Add(handle, position, collidable: false);
                    made++;
                }
            }
        }
    }

    // Does what events asked: brings or removes their NPCs, and clears away those that died.
    private void Bring(in SystemContext context, World world)
    {
        if (_stage is null || (_brought.Count == 0 && _stage.NpcRequests.Count == 0))
        {
            return;
        }

        _leaving.Clear();
        foreach (var handle in _brought.Keys)
        {
            if (
                !world.Entities.IsAlive(handle)
                || !world.Has<NpcState>(handle)
                || world.Read<NpcState>(handle).RespawnTick != 0
            )
            {
                _leaving.Add(handle);
            }
        }

        foreach (var handle in _leaving)
        {
            Dismiss(context, world, handle);
        }

        var made = 0;
        foreach (var request in _stage.NpcRequests)
        {
            if (request.Count == 0)
            {
                _leaving.Clear();
                foreach (var (handle, brought) in _brought)
                {
                    if (brought.Kind == request.Npc && world.Read<Position>(handle).Map == request.Map)
                    {
                        _leaving.Add(handle);
                    }
                }

                foreach (var handle in _leaving)
                {
                    Dismiss(context, world, handle);
                }

                continue;
            }

            if (!context.Content.Definitions.Npcs.TryGet(request.Npc, out var definition))
            {
                continue;
            }

            var alive = 0;
            foreach (var brought in _brought.Values)
            {
                alive += brought == (request.Placement, request.Npc) ? 1 : 0;
            }

            var missing = Math.Min(
                Math.Min(request.Count, SpawnNpcCommand.MaxCount) - alive,
                MaxBrought - _brought.Count
            );
            var collision = GetCollision(context);
            for (var ring = 1; ring <= 3 && missing > 0; ring++)
            {
                for (var y = -ring; y <= ring && missing > 0; y++)
                {
                    for (var x = -ring; x <= ring && missing > 0; x++)
                    {
                        var tile = new TilePosition(request.At.X + x, request.At.Y + y);
                        if (
                            Math.Max(Math.Abs(x), Math.Abs(y)) != ring
                            || collision.IsBlocked(request.Map, tile, EntityHandle.None)
                        )
                        {
                            continue;
                        }

                        var key = DeterministicEntityKeys.ForPlacedNpc(
                            context.Tick.WorldSeed,
                            context.Random.Zone,
                            context.Tick.Tick,
                            (int.MaxValue >> 16) - 1,
                            0,
                            made++
                        );
                        var handle = world.Create(key);
                        var position = new Position(request.Map, tile.ToWorldCenter(), Direction.Down);
                        Equip(
                            context,
                            world,
                            handle,
                            definition,
                            position,
                            NpcKit.EventSpawnIndex,
                            NpcMind.Empty,
                            NpcKit.Casts(definition)
                        );
                        context.Spatial.Add(handle, position, collidable: false);
                        _brought[handle] = (request.Placement, request.Npc);
                        missing--;
                    }
                }
            }
        }

        _stage.NpcRequests.Clear();
    }

    private void Dismiss(in SystemContext context, World world, EntityHandle handle)
    {
        _brought.Remove(handle);
        _stage!.Stop(handle);
        if (!world.Entities.IsAlive(handle))
        {
            return;
        }

        if (world.Has<Position>(handle))
        {
            var position = world.Read<Position>(handle);
            if (SpatialIndexSync.IsIndexed(context.Spatial, handle, position.Map, position.Tile))
            {
                context.Spatial.Remove(handle);
            }
        }

        if (context.Structural is { } structural)
        {
            structural.Destroy(new DestroyEntityCommand(handle));
        }
        else
        {
            _ = world.Destroy(handle);
        }
    }

    private static EntityHandle Foe(in NpcMind mind)
    {
        foreach (var entry in mind.Threat)
        {
            if (!entry.Foe.IsNone)
            {
                return entry.Foe;
            }
        }

        return EntityHandle.None;
    }

    /// <summary>Gets the collision view for the pinned content snapshot, rebuilding it only when inputs change.</summary>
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
            _collision = new MapCatalogCollision(
                context.Content.Maps,
                // NPCs never leave the ground, and stairs are closed to them.
                groundOnly: true
            );
        }

        return _collision;
    }

    /// <summary>One authored placement of the pinned content, in deterministic generation order.</summary>
    private readonly record struct PlacementEntry(
        MapId Map,
        int MapOrdinal,
        int PlacementIndex,
        int Slot,
        NpcPlacement Placement
    );
}
