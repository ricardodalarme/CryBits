using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Registration;

/// <summary>
/// Shared fixtures for the core gameplay system tests: content, a zone, a scheduler graph, and
/// deterministic entity factories.
/// </summary>
internal static class CoreSystemTestKit
{
    /// <summary>The zone identity every fixture belongs to.</summary>
    internal static readonly ZoneId Zone = new(Guid.Parse("a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d"));

    /// <summary>The content revision every fixture pins.</summary>
    internal static readonly ContentRevision Revision = new(Guid.Parse("b2c3d4e5-f6a7-4b8c-9d0e-1f2a3b4c5d6e"));

    /// <summary>The world seed every fixture derives its random streams from.</summary>
    internal const ulong WorldSeed = 0xC0FFEEUL;

    /// <summary>The primary map identity.</summary>
    internal static readonly MapId Map = new(Guid.Parse("11111111-2222-4333-8444-555555555555"));

    /// <summary>The second map identity used as a warp destination.</summary>
    internal static readonly MapId WarpMap = new(Guid.Parse("66666666-7777-4888-9999-aaaaaaaaaaaa"));

    /// <summary>The class identity used by player fixtures.</summary>
    internal static readonly ContentId<ClassDefinition> ClassId = new(
        Guid.Parse("22222222-3333-4444-8555-666666666666")
    );

    /// <summary>The NPC identity used by NPC fixtures.</summary>
    internal static readonly ContentId<NpcDefinition> NpcId = new(Guid.Parse("33333333-4444-4555-8666-777777777777"));

    /// <summary>The asset identity used by the map palette.</summary>
    internal static readonly AssetId Asset = new(Guid.Parse("44444444-5555-4666-8777-888888888888"));

    /// <summary>The tile the player class starts on.</summary>
    internal static readonly TilePosition ClassStart = new(1, 1);

    /// <summary>Creates a content snapshot with an eight-by-eight map and one class and NPC.</summary>
    /// <param name="rules">The game rules, or <see langword="null"/> for <see cref="GameRules.Default"/>.</param>
    /// <param name="blocked">The statically blocked tiles, or <see langword="null"/>.</param>
    /// <param name="attributes">The authored tile attributes, or <see langword="null"/>.</param>
    /// <param name="classStart">The class spawn tile, or <see langword="null"/> for <see cref="ClassStart"/>.</param>
    /// <param name="classStartMap">The class spawn map, or <see langword="null"/> for <see cref="Map"/>.</param>
    /// <param name="includeWarpMap">Whether the catalog also publishes <see cref="WarpMap"/>.</param>
    /// <param name="warps">The warps of the primary map.</param>
    /// <param name="warpsBack">The warps of the second map.</param>
    /// <param name="warpMapZone">The zone of the second map, or <see langword="null"/> for <see cref="Zone"/>.</param>
    /// <param name="areas">The rectangular areas of the primary map.</param>
    /// <param name="fightRule">Whether players fight on the primary map.</param>
    /// <param name="death">What the primary map changes about dying.</param>
    /// <param name="unattackableNpc">Whether nobody can hurt the dummy.</param>
    /// <returns>The pinned content snapshot.</returns>
    internal static ContentSnapshot NewContent(
        GameRules? rules = null,
        Func<TilePosition, bool>? blocked = null,
        Func<TilePosition, TileAttribute?>? attributes = null,
        TilePosition? classStart = null,
        MapId? classStartMap = null,
        bool includeWarpMap = false,
        ImmutableArray<WarpEdge> warps = default,
        ImmutableArray<WarpEdge> warpsBack = default,
        ZoneId? warpMapZone = null,
        ImmutableArray<MapArea> areas = default,
        MapFightRule fightRule = MapFightRule.Game,
        MapDeathRule death = default,
        bool unattackableNpc = false
    )
    {
        var start = classStart ?? ClassStart;
        var classes = new DefinitionCatalog<ClassDefinition>([
            new ClassDefinition
            {
                Id = ClassId,
                Name = new LocalizationKey("class.hero.name"),
                Sprite = Asset,
                AllowedGenders = Gender.Unisex,
                BaseStats = new StatBlock(2, 4, 3, 1, 1),
                BaseVitals = new Content.Definitions.Stats.Vitals(100, 50, 100, 50),
                StartMap = classStartMap ?? Map,
                StartPosition = start,
                StartDirection = Direction.Down,
            },
        ]);

        var npcs = new DefinitionCatalog<NpcDefinition>([
            new NpcDefinition
            {
                Id = NpcId,
                Name = new LocalizationKey("npc.dummy.name"),
                Sprite = Asset,
                Behavior = NpcBehavior.Aggressive,
                Stats = new StatBlock(1, 2, 0, 1, 0),
                Vitals = new Content.Definitions.Stats.Vitals(20, 0, 20, 0),
                AggroRangeTiles = 4,
                MovementSpeed = 64,
                ExperienceReward = 40,
                RespawnSeconds = 2,
                Unattackable = unattackableNpc,
            },
        ]);

        return new ContentSnapshot(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                classes,
                DefinitionCatalog<ItemDefinition>.Empty,
                npcs,
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty
            ),
            NewMapCatalog(blocked, attributes, includeWarpMap, warps, warpsBack, warpMapZone, areas, fightRule, death),
            AssetCatalog.Empty,
            rules ?? GameRules.Default,
            LocalizationSet.Empty
        );
    }

    /// <summary>Creates a single-chunk map catalog over an eight-by-eight map.</summary>
    /// <param name="blocked">The statically blocked tiles, or <see langword="null"/>.</param>
    /// <param name="attributes">The authored tile attributes, or <see langword="null"/>.</param>
    /// <param name="includeWarpMap">Whether the catalog also publishes <see cref="WarpMap"/> with no overrides.</param>
    /// <param name="warps">The warps of the primary map.</param>
    /// <param name="warpsBack">The warps of the second map.</param>
    /// <param name="warpMapZone">The zone of the second map, or <see langword="null"/> for <see cref="Zone"/>.</param>
    /// <param name="areas">The rectangular areas of the primary map.</param>
    /// <param name="fightRule">Whether players fight on the primary map.</param>
    /// <param name="death">What the primary map changes about dying.</param>
    /// <returns>The map catalog.</returns>
    internal static MapCatalog NewMapCatalog(
        Func<TilePosition, bool>? blocked = null,
        Func<TilePosition, TileAttribute?>? attributes = null,
        bool includeWarpMap = false,
        ImmutableArray<WarpEdge> warps = default,
        ImmutableArray<WarpEdge> warpsBack = default,
        ZoneId? warpMapZone = null,
        ImmutableArray<MapArea> areas = default,
        MapFightRule fightRule = MapFightRule.Game,
        MapDeathRule death = default
    )
    {
        var maps = new List<MapContent>
        {
            CreateMap(Map, "core-system-chunk", blocked, attributes, warps, areas: areas),
        };
        maps[0] = new MapContent(maps[0].Definition with { FightRule = fightRule, Death = death }, maps[0].Chunks);
        if (includeWarpMap)
        {
            maps.Add(
                CreateMap(
                    WarpMap,
                    "core-system-warp-chunk",
                    blocked: null,
                    attributes: null,
                    warps: warpsBack,
                    mapZone: warpMapZone
                )
            );
        }

        return new MapCatalog(maps);
    }

    /// <summary>Creates one published map with a single fully populated chunk.</summary>
    private static MapContent CreateMap(
        MapId id,
        string hashSeed,
        Func<TilePosition, bool>? blocked,
        Func<TilePosition, TileAttribute?>? attributes,
        ImmutableArray<WarpEdge> warps,
        ZoneId? mapZone = null,
        ImmutableArray<MapArea> areas = default
    )
    {
        var bounds = new TileRect(0, 0, 8, 8);
        var coordinate = new ChunkCoord(0, 0);
        var collision = CollisionMask.Empty;
        var authored = ImmutableDictionary.CreateBuilder<int, TileAttribute>();

        for (var localY = 0; localY < TileGeometry.ChunkSizeInTiles; localY++)
        {
            for (var localX = 0; localX < TileGeometry.ChunkSizeInTiles; localX++)
            {
                var tile = TileGeometry.GlobalTile(coordinate, localX, localY);
                if (blocked is not null && blocked(tile))
                {
                    collision = collision.WithBlocked(localX, localY, true);
                }

                var attribute = attributes?.Invoke(tile);
                if (attribute is not null)
                {
                    authored.Add(TileGeometry.LocalIndex(localX, localY), attribute);
                }
            }
        }

        var chunk = new MapChunk(
            coordinate,
            revision: 1,
            ContentHash.FromUtf8(hashSeed),
            TileLayer.Empty,
            TileLayer.Empty,
            collision,
            authored.ToImmutable()
        );

        var definition = new MapDefinition
        {
            Id = id,
            Zone = mapZone ?? Zone,
            Name = new LocalizationKey("map.core.name"),
            Bounds = bounds,
            Warps = warps.IsDefault ? [] : warps,
            Areas = areas.IsDefault ? [] : areas,
            Environment = MapEnvironment.Default,
            AssetPalette = [Asset],
            Chunks = new ChunkIndex([new ChunkEntry(coordinate, chunk.Hash)]),
            Revision = 1,
        };

        return new MapContent(definition, ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(coordinate, chunk));
    }

    /// <summary>Creates a game rule set, replacing only the rules a test cares about.</summary>
    /// <param name="movement">The movement rules, or <see langword="null"/> for the default.</param>
    /// <param name="combat">The combat rules, or <see langword="null"/> for the default.</param>
    /// <param name="vitals">The vital rules, or <see langword="null"/> for the default.</param>
    /// <param name="progression">The progression rules, or <see langword="null"/> for the default.</param>
    /// <returns>The composed rule set.</returns>
    internal static GameRules Rules(
        MovementRules? movement = null,
        CombatRules? combat = null,
        VitalsRules? vitals = null,
        ProgressionRules? progression = null
    ) =>
        new(
            movement ?? GameRules.Default.Movement,
            combat ?? GameRules.Default.Combat,
            vitals ?? GameRules.Default.Vitals,
            progression ?? GameRules.Default.Progression,
            GameRules.Default.Loot,
            GameRules.Default.Shops
        );

    /// <summary>Creates a world with every component type the core systems touch registered.</summary>
    /// <returns>The world.</returns>
    internal static World NewWorld()
    {
        return RpgWorld.Create();
    }

    /// <summary>Creates a deterministic, non-empty entity key.</summary>
    /// <param name="value">The value that identifies the key.</param>
    /// <returns>A non-empty key.</returns>
    internal static EntityKey Key(int value) => new(new Guid((uint)value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));

    /// <summary>Creates a zone fixture around a content snapshot.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="withSystems">Whether to build the standard five-system graph.</param>
    /// <param name="additional">Extra systems appended to the standard graph, such as a test producer.</param>
    /// <returns>The zone fixture.</returns>
    internal static CoreZone NewZone(ContentSnapshot content, bool withSystems = true, ISystem[]? additional = null) =>
        new(content, withSystems, additional);

    /// <summary>Adds a player entity to the world and indexes it.</summary>
    /// <param name="zone">The zone fixture that owns the world and index.</param>
    /// <param name="key">The entity key value.</param>
    /// <param name="tile">The spawn tile.</param>
    /// <param name="hp">The current hit points.</param>
    /// <param name="mp">The current magic points.</param>
    /// <param name="level">The character level.</param>
    /// <param name="experience">The accumulated experience.</param>
    /// <param name="endurance">The allocated endurance points.</param>
    /// <param name="intelligence">The allocated intelligence points.</param>
    /// <param name="strength">The allocated strength points.</param>
    /// <returns>The player handle.</returns>
    internal static EntityHandle AddPlayer(
        CoreZone zone,
        int key,
        TilePosition tile,
        int hp = 100,
        int mp = 50,
        int level = 1,
        long experience = 0,
        int endurance = 0,
        int intelligence = 0,
        int strength = 0
    )
    {
        var world = zone.World;
        var handle = world.Create(Key(key));
        var rules = zone.Content.Rules;

        world.Add(handle, new Position(CoreZone.Map, tile.ToWorldCenter(), Direction.Down));
        world.Add(handle, IdleMovement(rules.Movement.WalkUnitsPerTick));
        world.Add(handle, new VitalPools(hp, mp, 100, 50));
        world.Add(handle, new PlayerProfile(FixedString64.From("Hero"), ClassId, 0));
        world.Add(handle, new ProgressionState(experience, level, 0, strength, endurance, intelligence, 0, 0));
        world.Add(handle, new AttackState(EntityHandle.None, 0, rules.Combat.AttackCycleTicks));
        world.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        world.Add(handle, PathFollow.Empty);
        world.Add(handle, default(Shared.Death.DeathLocation));
        world.Add(handle, default(Shared.Death.RespawnLocation));

        zone.Spatial.Add(handle, new Position(CoreZone.Map, tile.ToWorldCenter(), Direction.Down), collidable: false);
        return handle;
    }

    /// <summary>Adds an NPC entity to the world and indexes it.</summary>
    /// <param name="zone">The zone fixture that owns the world and index.</param>
    /// <param name="key">The entity key value.</param>
    /// <param name="tile">The spawn tile.</param>
    /// <param name="hp">The current hit points.</param>
    /// <param name="respawnSeconds">The spawn point respawn delay.</param>
    /// <returns>The NPC handle.</returns>
    internal static EntityHandle AddNpc(CoreZone zone, int key, TilePosition tile, int hp = 20, int respawnSeconds = 2)
    {
        var world = zone.World;
        var handle = world.Create(Key(key));
        var rules = zone.Content.Rules;

        world.Add(handle, new Position(CoreZone.Map, tile.ToWorldCenter(), Direction.Down));
        world.Add(handle, IdleMovement(rules.Movement.WalkUnitsPerTick));
        world.Add(handle, new VitalPools(hp, 0, 20, 0));
        world.Add(handle, new NpcState(NpcId, EntityHandle.None, -1, 0));
        world.Add(handle, new AttackState(EntityHandle.None, 0, rules.Combat.AttackCycleTicks));
        world.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        world.Add(handle, PathFollow.Empty);
        world.Add(handle, new Spawn(NpcId, tile, respawnSeconds, 0));

        zone.Spatial.Add(handle, new Position(CoreZone.Map, tile.ToWorldCenter(), Direction.Down), collidable: false);
        return handle;
    }

    /// <summary>Creates an idle movement component.</summary>
    /// <param name="speed">The walking speed to carry on the idle state.</param>
    /// <returns>The idle movement component.</returns>
    internal static MovementState IdleMovement(int speed) => new(0, MovementMode.Walk, speed, Moving: false);

    /// <summary>Creates the standard five-system graph descriptors.</summary>
    /// <returns>The descriptors in declaration order.</returns>
    internal static SystemDescriptor[] Descriptors()
    {
        var places = RpgServer.CreateBuiltInPlaces();
        ISystem[] systems =
        [
            new MovementSystem(),
            new CombatSystem(places: places),
            new VitalsRegenSystem(),
            new LevelingSystem(),
            new DeathSystem(),
        ];

        var descriptors = new SystemDescriptor[systems.Length];
        for (var i = 0; i < systems.Length; i++)
        {
            descriptors[i] = systems[i] is IDescribedSystem described
                ? described.CreateDescriptor()
                : SystemDescriptor.FromInstance(systems[i]);
        }

        return descriptors;
    }
}

/// <summary>
/// One zone fixture: a world, its spatial index, its buffers, and the standard scheduler graph.
/// </summary>
internal sealed class CoreZone
{
    /// <summary>Creates the fixture.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="withSystems">Whether to build the standard graph.</param>
    /// <param name="additional">Extra systems appended to the standard graph.</param>
    internal CoreZone(ContentSnapshot content, bool withSystems, ISystem[]? additional = null)
    {
        Content = content;
        World = CoreSystemTestKit.NewWorld();
        Spatial = new ZoneSpatialIndex();
        Boundary = new BuffersPhaseBoundary(World);
        Random = new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone);
        Boundary.Commands.Clear();
        var descriptors = new List<SystemDescriptor>();
        if (withSystems)
        {
            descriptors.AddRange(CoreSystemTestKit.Descriptors());
        }

        if (additional is not null)
        {
            for (var i = 0; i < additional.Length; i++)
            {
                descriptors.Add(SystemDescriptor.FromInstance(additional[i]));
            }
        }

        Graph = SystemGraph.Build(World.Components, descriptors, Boundary);
    }

    /// <summary>The primary map identity of the fixture content.</summary>
    internal static MapId Map => CoreSystemTestKit.Map;

    /// <summary>The pinned content snapshot.</summary>
    internal ContentSnapshot Content { get; }

    /// <summary>The world the systems mutate.</summary>
    internal World World { get; }

    /// <summary>The zone spatial index.</summary>
    internal ZoneSpatialIndex Spatial { get; }

    /// <summary>The phase boundary that owns the buffers.</summary>
    internal BuffersPhaseBoundary Boundary { get; }

    /// <summary>The deterministic random streams.</summary>
    internal ZoneRandomStreams Random { get; }

    /// <summary>The scheduler graph.</summary>
    internal SystemGraph Graph { get; }

    /// <summary>Adds a command to the buffer the systems consume.</summary>
    /// <typeparam name="T">The command type.</typeparam>
    /// <param name="command">The command value.</param>
    internal void AddCommand<T>(in T command)
        where T : struct => Boundary.Commands.Add(in command);

    /// <summary>Builds the tick context shared by the systems of one tick.</summary>
    /// <param name="tick">The tick number.</param>
    /// <returns>The context.</returns>
    internal SystemContext Context(long tick) =>
        new(
            World,
            Content,
            new TickContext(new Tick(tick), new TickRate(30), CoreSystemTestKit.Revision, CoreSystemTestKit.WorldSeed),
            Spatial,
            Random,
            Boundary.Commands,
            Boundary.Events,
            Boundary.Structural
        );

    /// <summary>Runs one phase and clears the commands the phase consumed.</summary>
    /// <param name="phase">The phase to run.</param>
    /// <param name="tick">The tick number.</param>
    internal void RunPhase(SystemPhase phase, long tick)
    {
        var context = Context(tick);
        Graph.ExecutePhase(phase, in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Runs every phase of a tick and clears the commands the tick consumed.</summary>
    /// <param name="tick">The tick number.</param>
    internal void RunTick(long tick)
    {
        var context = Context(tick);
        Graph.Execute(in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Runs the simulation and post-simulation phases of a tick in order.</summary>
    /// <param name="tick">The tick number.</param>
    internal void RunGameplay(long tick)
    {
        RunPhase(SystemPhase.Simulation, tick);
        RunPhase(SystemPhase.PostSimulation, tick);
    }

    /// <summary>Stages an event so that the next phase reads it as the previous phase's generation.</summary>
    /// <typeparam name="T">The event type.</typeparam>
    /// <param name="event">The event value.</param>
    internal void StageEvent<T>(in T @event)
        where T : struct
    {
        Boundary.Events.BeginPhase();
        Boundary.Events.Emit(in @event);
        Boundary.Events.EndPhase();
    }

    /// <summary>Reads the events the last completed phase emitted.</summary>
    /// <typeparam name="T">The event type.</typeparam>
    /// <returns>The readable events of that type.</returns>
    internal ReadOnlySpan<T> Events<T>()
        where T : struct => Boundary.Events.Read<T>();
}
