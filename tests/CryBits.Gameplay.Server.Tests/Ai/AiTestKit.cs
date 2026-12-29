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
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Ai;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Ai;

/// <summary>
/// Shared fixtures for the W4-I AI tests: a small open map, the four NPC behaviours, and a scheduler
/// graph with the path, aggro, brain, and movement systems.
/// </summary>
internal static class AiTestKit
{
    /// <summary>The zone identity every fixture belongs to.</summary>
    internal static readonly ZoneId Zone = CoreSystemTestKit.Zone;

    /// <summary>The content revision every fixture pins.</summary>
    internal static readonly ContentRevision Revision = CoreSystemTestKit.Revision;

    /// <summary>The world seed every fixture derives its random streams from.</summary>
    internal const ulong WorldSeed = CoreSystemTestKit.WorldSeed;

    /// <summary>The primary map identity.</summary>
    internal static readonly MapId Map = CoreSystemTestKit.Map;

    /// <summary>A second published map used for cross-map and two-zone fixtures.</summary>
    internal static readonly MapId SecondMap = CoreSystemTestKit.WarpMap;

    /// <summary>The zone identity of <see cref="SecondMap"/> when a two-zone catalog is requested.</summary>
    internal static readonly ZoneId OtherZone = new(Guid.Parse("bbbbbbbb-cccc-4ddd-8eee-ffffffffffff"));

    /// <summary>The class identity used by player fixtures.</summary>
    internal static readonly ContentId<ClassDefinition> HeroClass = CoreSystemTestKit.ClassId;

    /// <summary>An aggressive NPC with a four-tile aggro range.</summary>
    internal static readonly ContentId<NpcDefinition> AggressiveNpc = new(
        Guid.Parse("33333333-4444-4555-8666-777777777701")
    );

    /// <summary>A wandering NPC.</summary>
    internal static readonly ContentId<NpcDefinition> WanderNpc = new(
        Guid.Parse("33333333-4444-4555-8666-777777777702")
    );

    /// <summary>A fleeing NPC.</summary>
    internal static readonly ContentId<NpcDefinition> FleeNpc = new(Guid.Parse("33333333-4444-4555-8666-777777777703"));

    /// <summary>An idle NPC.</summary>
    internal static readonly ContentId<NpcDefinition> IdleNpc = new(Guid.Parse("33333333-4444-4555-8666-777777777704"));

    /// <summary>The tile the map is centred on for most fixtures.</summary>
    internal static readonly TilePosition Center = new(4, 4);

    /// <summary>Creates a content snapshot with one eight-by-eight map and the four behaviours.</summary>
    /// <param name="blocked">The statically blocked tiles, or <see langword="null"/>.</param>
    /// <param name="placements">The authored NPC placements, or <see langword="null"/> for none.</param>
    /// <param name="includeSecondMap">Whether the catalog also publishes <see cref="SecondMap"/>.</param>
    /// <param name="secondPlacements">The authored placements of the second map, or <see langword="null"/>.</param>
    /// <param name="bounds">The map bounds, or <see langword="null"/> for eight by eight tiles.</param>
    /// <param name="movement">The movement rules, or <see langword="null"/> for the default fast walk.</param>
    /// <param name="npcSpeed">The walking speed of the aggressive fixture NPC.</param>
    /// <param name="aggroRangeTiles">The aggro range of the aggressive fixture NPC.</param>
    /// <param name="secondMapZone">
    /// The zone that owns <see cref="SecondMap"/>, or <see langword="null"/> for <see cref="OtherZone"/>.
    /// </param>
    /// <param name="clock">Day and night; none by default.</param>
    /// <param name="aggressiveAppears">When the aggressive NPC is about.</param>
    /// <param name="attributes">The authored tile attributes, or <see langword="null"/>.</param>
    /// <returns>The pinned content snapshot.</returns>
    internal static ContentSnapshot NewContent(
        Func<TilePosition, bool>? blocked = null,
        ImmutableArray<NpcPlacement>? placements = null,
        bool includeSecondMap = false,
        ImmutableArray<NpcPlacement>? secondPlacements = null,
        TileRect? bounds = null,
        MovementRules? movement = null,
        int npcSpeed = 64,
        int aggroRangeTiles = 4,
        ZoneId? secondMapZone = null,
        ClockRules clock = default,
        NpcPresence aggressiveAppears = NpcPresence.Always,
        Func<TilePosition, TileAttribute?>? attributes = null
    )
    {
        var classes = new DefinitionCatalog<ClassDefinition>([
            new ClassDefinition
            {
                Id = HeroClass,
                Name = new LocalizationKey("class.hero.name"),
                Sprite = CoreSystemTestKit.Asset,
                AllowedGenders = Gender.Unisex,
                BaseStats = new StatBlock(2, 4, 3, 1, 1),
                BaseVitals = new Content.Definitions.Stats.Vitals(100, 50, 100, 50),
                StartMap = Map,
                StartPosition = new TilePosition(1, 1),
                StartDirection = Direction.Down,
            },
        ]);

        var npcs = new DefinitionCatalog<NpcDefinition>([
            Npc(AggressiveNpc, NpcBehavior.Aggressive, npcSpeed, aggroRangeTiles) with
            {
                Appears = aggressiveAppears,
            },
            Npc(WanderNpc, NpcBehavior.Wander),
            Npc(FleeNpc, NpcBehavior.Flee),
            Npc(IdleNpc, NpcBehavior.Idle),
        ]);

        var rules = new GameRules(
            movement ?? new MovementRules(1024, 1024, 3, 2),
            GameRules.Default.Combat,
            new VitalsRules(0, 0, 0),
            GameRules.Default.Progression,
            GameRules.Default.Loot,
            GameRules.Default.Shops
        )
        {
            Clock = clock,
        };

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
            NewMapCatalog(
                blocked,
                placements,
                includeSecondMap,
                secondPlacements,
                bounds,
                secondMapZone,
                attributes: attributes
            ),
            AssetCatalog.Empty,
            rules,
            LocalizationSet.Empty
        );
    }

    /// <summary>Creates one NPC definition with the requested behaviour.</summary>
    private static NpcDefinition Npc(
        ContentId<NpcDefinition> id,
        NpcBehavior behavior,
        int speed = 64,
        int aggroRangeTiles = 4
    ) =>
        new()
        {
            Id = id,
            Name = new LocalizationKey("npc.ai.name"),
            Sprite = CoreSystemTestKit.Asset,
            Behavior = behavior,
            Stats = new StatBlock(1, 1, 1, 1, 1),
            Vitals = new Content.Definitions.Stats.Vitals(20, 0, 20, 0),
            AggroRangeTiles = aggroRangeTiles,
            MovementSpeed = speed,
            ExperienceReward = 10,
            RespawnSeconds = 2,
        };

    /// <summary>Creates a single-chunk map catalog over an eight-by-eight map.</summary>
    /// <param name="blocked">The statically blocked tiles, or <see langword="null"/>.</param>
    /// <param name="placements">The authored NPC placements, or <see langword="null"/> for none.</param>
    /// <param name="includeSecondMap">Whether the catalog also publishes <see cref="SecondMap"/>.</param>
    /// <param name="secondPlacements">The authored placements of the second map, or <see langword="null"/>.</param>
    /// <param name="bounds">The map bounds, or <see langword="null"/> for eight by eight tiles.</param>
    /// <param name="secondMapZone">
    /// The zone that owns <see cref="SecondMap"/>, or <see langword="null"/> for <see cref="OtherZone"/>.
    /// </param>
    /// <param name="attributes">The authored tile attributes, or <see langword="null"/>.</param>
    /// <returns>The map catalog.</returns>
    internal static MapCatalog NewMapCatalog(
        Func<TilePosition, bool>? blocked = null,
        ImmutableArray<NpcPlacement>? placements = null,
        bool includeSecondMap = false,
        ImmutableArray<NpcPlacement>? secondPlacements = null,
        TileRect? bounds = null,
        ZoneId? secondMapZone = null,
        Func<TilePosition, TileAttribute?>? attributes = null
    )
    {
        var maps = new List<MapContent>
        {
            CreateMap(Map, Zone, "ai-kit-chunk", blocked, placements, bounds, attributes),
        };

        if (includeSecondMap)
        {
            maps.Add(
                CreateMap(
                    SecondMap,
                    secondMapZone ?? OtherZone,
                    "ai-kit-chunk-2",
                    blocked: null,
                    secondPlacements,
                    bounds
                )
            );
        }

        return new MapCatalog(maps);
    }

    /// <summary>Creates one published eight-by-eight map with a single chunk.</summary>
    private static ImmutableDictionary<int, TileAttribute> Attributes(
        ChunkCoord coordinate,
        Func<TilePosition, TileAttribute?>? attributes
    )
    {
        var authored = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        for (var y = 0; attributes is not null && y < TileGeometry.ChunkSizeInTiles; y++)
        {
            for (var x = 0; x < TileGeometry.ChunkSizeInTiles; x++)
            {
                if (attributes(TileGeometry.GlobalTile(coordinate, x, y)) is { } attribute)
                {
                    authored.Add(TileGeometry.LocalIndex(x, y), attribute);
                }
            }
        }

        return authored.ToImmutable();
    }

    private static MapContent CreateMap(
        MapId id,
        ZoneId zone,
        string hashSeed,
        Func<TilePosition, bool>? blocked,
        ImmutableArray<NpcPlacement>? placements,
        TileRect? mapBounds,
        Func<TilePosition, TileAttribute?>? attributes = null
    )
    {
        var bounds = mapBounds ?? new TileRect(0, 0, 8, 8);
        var coordinate = new ChunkCoord(0, 0);
        var collision = CollisionMask.Empty;

        for (var localY = 0; localY < TileGeometry.ChunkSizeInTiles; localY++)
        {
            for (var localX = 0; localX < TileGeometry.ChunkSizeInTiles; localX++)
            {
                var tile = TileGeometry.GlobalTile(coordinate, localX, localY);
                if (blocked is not null && blocked(tile))
                {
                    collision = collision.WithBlocked(localX, localY, true);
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
            Attributes(coordinate, attributes)
        );

        var definition = new MapDefinition
        {
            Id = id,
            Zone = zone,
            Name = new LocalizationKey("map.ai.name"),
            Bounds = bounds,
            Environment = MapEnvironment.Default,
            AssetPalette = [CoreSystemTestKit.Asset],
            Chunks = new ChunkIndex([new ChunkEntry(coordinate, chunk.Hash)]),
            Npcs = placements ?? [],
            Revision = 1,
        };

        return new MapContent(definition, ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(coordinate, chunk));
    }

    /// <summary>Creates a world with every component the AI graph declares registered.</summary>
    /// <returns>The world.</returns>
    internal static World NewWorld()
    {
        return RpgWorld.Create();
    }

    /// <summary>Creates a deterministic, non-empty entity key.</summary>
    /// <param name="value">The value that identifies the key.</param>
    /// <returns>A non-empty key.</returns>
    internal static EntityKey Key(int value) => CoreSystemTestKit.Key(value);

    /// <summary>Creates an idle movement component centred on a tile.</summary>
    /// <param name="speed">The walking speed to carry on the idle state.</param>
    /// <returns>The idle movement component.</returns>
    internal static MovementState IdleMovement(int speed) => new(0, MovementMode.Walk, speed, Moving: false);

    /// <summary>Adds an idle player to the world and indexes it.</summary>
    internal static EntityHandle AddPlayer(AiZone zone, int key, TilePosition tile, int hp = 100) =>
        AddPlayer(zone.World, zone.Spatial, key, tile, hp);

    /// <summary>Adds an idle player to a world and indexes it.</summary>
    internal static EntityHandle AddPlayer(
        World world,
        ZoneSpatialIndex spatial,
        int key,
        TilePosition tile,
        int hp = 100
    )
    {
        var handle = world.Create(Key(key));
        var position = new Position(Map, tile.ToWorldCenter(), Direction.Down);

        world.Add(handle, position);
        world.Add(handle, IdleMovement(1024));
        world.Add(handle, new VitalPools(hp, 0, 100, 0));
        world.Add(handle, new PlayerProfile(FixedString64.From("Hero"), HeroClass, 0));
        world.Add(handle, new AttackState(EntityHandle.None, 0, 1));
        spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Adds an NPC with the components the brain reads and indexes it.</summary>
    internal static EntityHandle AddNpc(
        AiZone zone,
        int key,
        TilePosition tile,
        ContentId<NpcDefinition> definition,
        int hp = 20
    ) => AddNpc(zone.World, zone.Spatial, key, tile, definition, hp);

    /// <summary>Adds an NPC to a world and indexes it.</summary>
    internal static EntityHandle AddNpc(
        World world,
        ZoneSpatialIndex spatial,
        int key,
        TilePosition tile,
        ContentId<NpcDefinition> definition,
        int hp = 20,
        MapId? map = null
    )
    {
        var handle = world.Create(Key(key));
        var position = new Position(map ?? Map, tile.ToWorldCenter(), Direction.Down);

        world.Add(handle, position);
        world.Add(handle, IdleMovement(64));
        world.Add(handle, new VitalPools(hp, 0, 20, 0));
        world.Add(handle, new NpcState(definition, EntityHandle.None, 0, 0));
        world.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        world.Add(handle, new AttackState(EntityHandle.None, 0, 1));
        world.Add(handle, PathFollow.Empty);
        world.Add(handle, new Spawn(definition, tile, 2, 0, map ?? Map));
        spatial.Add(handle, position, collidable: false);
        return handle;
    }
}

/// <summary>One AI zone fixture: world, spatial index, buffers, and the AI scheduler graph.</summary>
internal sealed class AiZone
{
    /// <summary>Creates the fixture.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    internal AiZone(ContentSnapshot content)
    {
        Content = content;
        World = AiTestKit.NewWorld();
        Spatial = new ZoneSpatialIndex();
        Boundary = new BuffersPhaseBoundary(World);
        Random = new ZoneRandomStreams(AiTestKit.WorldSeed, AiTestKit.Zone);

        ISystem[] systems = [new AggroSystem(), Brain, new MovementSystem()];

        var descriptors = new SystemDescriptor[systems.Length];
        for (var index = 0; index < systems.Length; index++)
        {
            descriptors[index] = SystemDescriptor.FromInstance(systems[index]);
        }

        Graph = SystemGraph.Build(World.Components, descriptors, Boundary);
    }

    /// <summary>The planning system, for its search counter.</summary>
    internal NpcBrainSystem Brain { get; } = new();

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

    /// <summary>The validated scheduler graph.</summary>
    internal SystemGraph Graph { get; }

    /// <summary>Runs one phase at a tick.</summary>
    internal void RunPhase(SystemPhase phase, long tick)
    {
        var context = Context(tick);
        Graph.ExecutePhase(phase, in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Runs the pre-simulation and simulation phases of a tick.</summary>
    internal void RunGameplay(long tick)
    {
        var context = Context(tick);
        Graph.ExecutePhase(SystemPhase.PreSimulation, in context);
        Graph.ExecutePhase(SystemPhase.Simulation, in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Builds the tick context shared by the systems of one tick.</summary>
    internal SystemContext Context(long tick) =>
        new(
            World,
            Content,
            new TickContext(new Tick(tick), new TickRate(30), AiTestKit.Revision, AiTestKit.WorldSeed),
            Spatial,
            Random,
            Boundary.Commands,
            Boundary.Events,
            Boundary.Structural
        );
}
