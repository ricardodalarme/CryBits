using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Ai;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Equipment;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Tests.Ai;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Spawning;

/// <summary>Verifies deterministic NPC placement spawning and the respawn lifecycle.</summary>
public sealed class NpcSpawningTests
{
    private static readonly TilePosition PlacementTile = new(3, 3);

    /// <summary>One who only comes out at night is spawned at dusk and sent home at dawn.</summary>
    [Fact]
    public void Spawn_system_brings_the_night_folk_out_at_dusk_and_home_at_dawn()
    {
        // A day of 24 minutes starting at 18:00: a game hour is 1800 ticks.
        var clock = new Content.Rules.ClockRules
        {
            DayMinutes = 24,
            StartHour = 18,
            DawnHour = 6,
            DuskHour = 19,
        };
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile)],
                clock: clock,
                aggressiveAppears: NpcPresence.ByNight
            )
        );

        zone.RunTick(0);
        Assert.Empty(zone.Npcs());

        zone.RunTick(1800);
        var npc = Assert.Single(zone.Npcs());

        zone.RunTick(1800 + (11 * 1800));
        Assert.Empty(zone.Npcs());
        Assert.False(zone.World.Entities.IsAlive(npc));
        zone.Spatial.Validate(zone.World);

        zone.RunTick(1800 + (24 * 1800));
        Assert.Single(zone.Npcs());
    }

    /// <summary>Every NPC of every placement of every map has its own key.</summary>
    [Fact]
    public void Placed_npc_keys_never_collide()
    {
        var keys = new HashSet<EntityKey>();
        foreach (var map in new[] { 0, 1, 255, 256, 512 })
        {
            foreach (var placement in new[] { 0, 1, 65535 })
            {
                for (var slot = 0; slot < NpcPlacement.MaxCount; slot++)
                {
                    Assert.True(
                        keys.Add(
                            DeterministicEntityKeys.ForPlacedNpc(
                                AiTestKit.WorldSeed,
                                AiTestKit.Zone,
                                new Tick(0),
                                map,
                                placement,
                                slot
                            )
                        )
                    );
                }
            }
        }
    }

    /// <summary>With every other tile taken, an area waits instead of appearing next to a player.</summary>
    [Fact]
    public void Spawn_area_never_appears_beside_a_player()
    {
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [new NpcPlacement(AiTestKit.IdleNpc, new TilePosition(3, 3)) { Radius = 2 }]
            )
        );
        var player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 9, new TilePosition(3, 4));

        zone.RunTick(0);

        Assert.Empty(zone.Npcs());
        Assert.True(zone.World.Entities.IsAlive(player));
    }

    /// <summary>What a guard kills alone leaves no loot; whoever helped still gets the experience.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(5, true)]
    [InlineData(0, false)] // Only called on by someone calling for help: no damage done.
    public void A_kill_between_npcs_rewards_only_a_player_who_helped(int? damage, bool helped)
    {
        var gold = new ContentId<ItemDefinition>(Guid.Parse("44444444-4444-4444-8444-000000000001"));
        var content = AiTestKit.NewContent(
            placements:
            [
                new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(2, 2)),
                new NpcPlacement(AiTestKit.IdleNpc, new TilePosition(3, 2)),
            ]
        );
        var guard = content.Definitions.Npcs.Get(AiTestKit.AggressiveNpc);
        var wolf = content.Definitions.Npcs.Get(AiTestKit.IdleNpc);
        content = content.WithDefinitions(
            new DefinitionSet(
                content.Definitions.Classes,
                new DefinitionCatalog<ItemDefinition>([
                    new ItemDefinition
                    {
                        Id = gold,
                        Name = new LocalizationKey("item.gold.name"),
                        Icon = CoreSystemTestKit.Asset,
                        Kind = ItemKind.Currency,
                        Stackable = true,
                        MaxStack = 999,
                        Price = 1,
                    },
                ]),
                new DefinitionCatalog<NpcDefinition>([
                    guard with
                    {
                        Behavior = NpcBehavior.Idle,
                        Faction = "town",
                        Enemies = ["beasts"],
                        Rules = BehaviorRules.Preset(BehaviorPreset.Brawler),
                        Stats = new StatBlock(30, 1, 1, 30, 1),
                    },
                    wolf with
                    {
                        Faction = "beasts",
                        Drops = [new LootEntry(gold, 1000, 1, 1)],
                    },
                ]),
                content.Definitions.Shops,
                content.Definitions.Tilesets
            )
        );
        var zone = new SpawnZone(content);
        var player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 9, new TilePosition(7, 7));
        zone.World.Add(player, new ProgressionState(0, 1, 0, 0, 0, 0, 0, 0));
        zone.RunTick(0);
        var prey = zone.Npcs().Single(npc => zone.World.Read<NpcState>(npc).Definition == AiTestKit.IdleNpc);
        if (damage is { } dealt)
        {
            using var mind = zone.World.Write<NpcMind>(prey);
            mind.Value = mind.Value.Angered(player, dealt);
        }

        for (var tick = 1; tick < 600 && zone.World.Read<NpcState>(prey).RespawnTick == 0; tick++)
        {
            zone.RunTick(tick);
        }

        Assert.NotEqual(0, zone.World.Read<NpcState>(prey).RespawnTick);
        Assert.Equal(helped ? 10 : 0, zone.World.Read<ProgressionState>(player).Experience);
        Assert.Equal(helped ? 1 : 0, zone.Grounds().Length);
    }

    /// <summary>A placement with a night tile is walked to at dusk and left again at dawn.</summary>
    [Fact]
    public void A_merchant_goes_to_its_night_tile_and_comes_back()
    {
        var clock = new Content.Rules.ClockRules
        {
            DayMinutes = 24,
            StartHour = 18,
            DawnHour = 6,
            DuskHour = 19,
        };
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements:
                [
                    new NpcPlacement(AiTestKit.IdleNpc, new TilePosition(2, 2))
                    {
                        NightPosition = new TilePosition(6, 5),
                    },
                ],
                clock: clock
            )
        );

        zone.RunTick(0);
        var merchant = Assert.Single(zone.Npcs());
        for (var tick = 1800; tick < 2100; tick++)
        {
            zone.RunTick(tick);
        }

        Assert.Equal(new TilePosition(6, 5), zone.World.Read<Position>(merchant).Tile);

        for (var tick = 1800 + (11 * 1800); tick < 1800 + (11 * 1800) + 300; tick++)
        {
            zone.RunTick(tick);
        }

        Assert.Equal(new TilePosition(2, 2), zone.World.Read<Position>(merchant).Tile);
    }

    /// <summary>A guard's swing is wide, and a player standing in it is not its foe.</summary>
    [Fact]
    public void A_guards_swing_at_a_wolf_leaves_the_player_beside_it_alone()
    {
        var content = AiTestKit.NewContent(
            placements:
            [
                new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(2, 2)),
                new NpcPlacement(AiTestKit.IdleNpc, new TilePosition(3, 2)),
            ]
        );
        var guard = content.Definitions.Npcs.Get(AiTestKit.AggressiveNpc);
        var wolf = content.Definitions.Npcs.Get(AiTestKit.IdleNpc);
        content = content.WithDefinitions(
            new DefinitionSet(
                content.Definitions.Classes,
                content.Definitions.Items,
                new DefinitionCatalog<NpcDefinition>([
                    guard with
                    {
                        Behavior = NpcBehavior.Idle,
                        Faction = "town",
                        Enemies = ["beasts"],
                        Rules = BehaviorRules.Preset(BehaviorPreset.Brawler),
                        Stats = new StatBlock(10, 1, 1, 10, 1),
                    },
                    wolf with
                    {
                        Faction = "beasts",
                        Vitals = new Content.Definitions.Stats.Vitals(9000, 0, 9000, 0),
                    },
                ]),
                content.Definitions.Shops,
                content.Definitions.Tilesets
            )
        );
        var zone = new SpawnZone(content);
        var player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 9, new TilePosition(3, 2));
        var before = zone.World.Read<VitalPools>(player).Hp;

        var lowest = before;
        for (var tick = 0; tick < 200; tick++)
        {
            zone.RunTick(tick);
            lowest = Math.Min(lowest, zone.World.Read<VitalPools>(player).Hp);
        }

        var prey = zone.Npcs().Single(npc => zone.World.Read<NpcState>(npc).Definition == AiTestKit.IdleNpc);
        Assert.True(zone.World.Read<VitalPools>(prey).Hp < 9000);
        Assert.Equal(before, lowest);
    }

    /// <summary>An area keeps its number of several kinds around its tile, more of them at night.</summary>
    [Fact]
    public void Spawn_area_keeps_its_count_of_each_time_of_day()
    {
        var clock = new Content.Rules.ClockRules
        {
            DayMinutes = 24,
            StartHour = 12,
            DawnHour = 6,
            DuskHour = 19,
        };
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements:
                [
                    new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(4, 4))
                    {
                        Radius = 3,
                        Count = 4,
                        NightCount = 7,
                        Others = [new SpawnChoice(AiTestKit.WanderNpc, 1), new SpawnChoice(AiTestKit.IdleNpc, 1)],
                    },
                ],
                clock: clock
            )
        );

        zone.RunTick(0);
        var day = zone.Npcs().ToArray();
        Assert.Equal(4, day.Length);
        Assert.True(day.Select(npc => zone.World.Read<NpcState>(npc).Definition).Distinct().Count() > 1);
        Assert.Equal(4, day.Select(npc => zone.World.Read<Position>(npc).Tile).Distinct().Count());
        Assert.All(day, npc =>
        {
            var tile = zone.World.Read<Position>(npc).Tile;
            Assert.True(Math.Abs(tile.X - 4) <= 3 && Math.Abs(tile.Y - 4) <= 3);
            Assert.Equal(tile, zone.World.Read<Spawn>(npc).SpawnTile);
        });

        zone.RunTick(7 * 1800);
        Assert.Equal(7, zone.Npcs().Count());

        zone.RunTick(19 * 1800);
        Assert.Equal(4, zone.Npcs().Count());
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A placement is materialized once, with the placement respawn override (ADR-026).</summary>
    [Fact]
    public void Spawn_system_materializes_a_placement_once()
    {
        var zone = new SpawnZone(Content(new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile, 7)));

        zone.RunTick(0);
        var handle = Assert.Single(zone.Npcs());
        zone.RunTick(1);

        Assert.Equal(handle, Assert.Single(zone.Npcs()));
        Assert.Equal(PlacementTile, zone.World.Read<Position>(handle).Tile);
        Assert.Equal(0, zone.World.Read<NpcState>(handle).SpawnIndex);
        Assert.Equal(7, zone.World.Read<Spawn>(handle).RespawnSeconds);
        Assert.Equal(AiTestKit.Map, zone.World.Read<Spawn>(handle).SpawnMap);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>An exact world position between tile centers is where the NPC spawns.</summary>
    [Fact]
    public void Spawn_system_uses_an_exact_world_position_between_tiles()
    {
        var world = new WorldPosition((3 * WorldUnits.PerTile) + 256, (3 * WorldUnits.PerTile) + 768);
        var zone = new SpawnZone(Content(new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile, world: world)));

        zone.RunTick(0);

        var handle = Assert.Single(zone.Npcs());
        Assert.Equal(world, zone.World.Read<Position>(handle).World);
        Assert.Equal(PlacementTile, zone.World.Read<Position>(handle).Tile);
    }

    /// <summary>Two runs of the same tick create the same deterministic key.</summary>
    [Fact]
    public void Placement_key_is_deterministic()
    {
        var first = new SpawnZone(Content(new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile)));
        var second = new SpawnZone(Content(new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile)));

        first.RunTick(0);
        second.RunTick(0);

        var firstNpc = Assert.Single(first.Npcs());
        var secondNpc = Assert.Single(second.Npcs());

        Assert.Equal(first.World.Entities.Key(firstNpc), second.World.Entities.Key(secondNpc));
        Assert.False(first.World.Entities.Key(firstNpc).IsEmpty);
    }

    /// <summary>A placement on a blocked tile never spawns.</summary>
    [Fact]
    public void Placement_on_a_blocked_tile_is_deferred()
    {
        var zone = new SpawnZone(
            Content(new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile), blocked: tile => tile == PlacementTile)
        );

        zone.RunTick(0);

        Assert.Empty(zone.Npcs());
    }

    /// <summary>A placement authored for another zone is never materialized by this zone.</summary>
    [Fact]
    public void Placement_in_another_zone_is_skipped()
    {
        var content = AiTestKit.NewContent(
            placements: [new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile)],
            includeSecondMap: true,
            secondPlacements: [new NpcPlacement(AiTestKit.WanderNpc, new TilePosition(5, 5))]
        );
        var zone = new SpawnZone(content);

        zone.RunTick(0);

        var npc = Assert.Single(zone.Npcs());
        Assert.Equal(AiTestKit.Map, zone.World.Read<Position>(npc).Map);
        Assert.Equal(AiTestKit.AggressiveNpc, zone.World.Read<NpcState>(npc).Definition);
    }

    /// <summary>A blocked preferred tile falls back to the first free cardinal neighbour.</summary>
    [Fact]
    public void Respawn_falls_back_to_a_free_neighbour()
    {
        var spawn = new TilePosition(2, 2);
        var zone = new SpawnZone(Content(blocked: tile => tile == spawn));
        var npc = AiTestKit.AddNpc(zone.World, zone.Spatial, 1, new TilePosition(2, 4), AiTestKit.AggressiveNpc, hp: 0);

        using (var write = zone.World.Write<Spawn>(npc))
        {
            write.Value = zone.World.Read<Spawn>(npc) with { SpawnTile = spawn };
        }

        using (var write = zone.World.Write<NpcState>(npc))
        {
            write.Value = zone.World.Read<NpcState>(npc) with { RespawnTick = 5 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 5);

        Assert.Equal(20, zone.World.Read<VitalPools>(npc).Hp);
        Assert.Equal(new TilePosition(2, 1), zone.World.Read<Position>(npc).Tile);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A death on another map returns the NPC to its authored spawn map.</summary>
    [Fact]
    public void Cross_map_respawn_returns_to_the_spawn_map()
    {
        var zone = new SpawnZone(AiTestKit.NewContent(includeSecondMap: true));
        var npc = AiTestKit.AddNpc(
            zone.World,
            zone.Spatial,
            1,
            new TilePosition(2, 2),
            AiTestKit.AggressiveNpc,
            hp: 0,
            map: AiTestKit.SecondMap
        );

        using (var write = zone.World.Write<Spawn>(npc))
        {
            write.Value = new Spawn(AiTestKit.AggressiveNpc, new TilePosition(3, 3), 2, 0, AiTestKit.Map);
        }

        using (var write = zone.World.Write<NpcState>(npc))
        {
            write.Value = zone.World.Read<NpcState>(npc) with { RespawnTick = 5 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 5);

        var position = zone.World.Read<Position>(npc);
        Assert.Equal(AiTestKit.Map, position.Map);
        Assert.Equal(new TilePosition(3, 3), position.Tile);
        Assert.Equal(20, zone.World.Read<VitalPools>(npc).Hp);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A warped NPC still owns its placement slot and is not spawned twice.</summary>
    [Fact]
    public void Warped_npc_does_not_duplicate_its_placement()
    {
        var content = AiTestKit.NewContent(
            placements: [new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile)],
            includeSecondMap: true
        );
        var zone = new SpawnZone(content);

        zone.RunTick(0);
        var npc = Assert.Single(zone.Npcs());
        var oldPosition = zone.World.Read<Position>(npc);
        var newPosition = oldPosition with { Map = AiTestKit.SecondMap, World = PlacementTile.ToWorldCenter() };

        using (var write = zone.World.Write<Position>(npc))
        {
            write.Value = newPosition;
        }

        zone.Spatial.Move(npc, oldPosition, newPosition, collidable: false);
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Single(zone.Npcs());
        Assert.Equal(AiTestKit.SecondMap, zone.World.Read<Position>(zone.Npcs()[0]).Map);
    }

    /// <summary>A due respawn restores vitals, placement, and transient state, then emits the fact.</summary>
    [Fact]
    public void Respawn_restores_the_npc_and_clears_transient_state()
    {
        var zone = new SpawnZone(Content());
        var npc = AiTestKit.AddNpc(zone.World, zone.Spatial, 1, new TilePosition(2, 2), AiTestKit.AggressiveNpc, hp: 0);
        zone.World.Add(
            npc,
            new ZoneTransfer(
                new ZoneId(Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee")),
                AiTestKit.Map,
                new TilePosition(1, 1),
                TransferState.Committed
            )
        );

        using (var write = zone.World.Write<NpcState>(npc))
        {
            write.Value = zone.World.Read<NpcState>(npc) with { RespawnTick = 5, Target = EntityHandle.None };
        }

        using (var write = zone.World.Write<Aggro>(npc))
        {
            write.Value = new Aggro(EntityHandle.None, 1, 4);
        }

        using (var write = zone.World.Write<PathFollow>(npc))
        {
            write.Value = new PathFollow(new WorldPosition(9000, 0), Active: true);
        }

        zone.RunPhase(SystemPhase.PostSimulation, 5);

        Assert.Equal(20, zone.World.Read<VitalPools>(npc).Hp);
        Assert.Equal(new TilePosition(2, 2), zone.World.Read<Position>(npc).Tile);
        Assert.Equal(0, zone.World.Read<NpcState>(npc).RespawnTick);
        Assert.False(zone.World.Read<Aggro>(npc).HasTarget);
        Assert.False(zone.World.Read<AttackState>(npc).HasTarget);
        Assert.False(zone.World.Read<PathFollow>(npc).Active);
        Assert.False(zone.World.Read<ZoneTransfer>(npc).HasTarget);

        var events = zone.Events<EntityRespawnedEvent>();
        var respawned = Assert.Single(events.ToArray());
        Assert.Equal(npc, respawned.Entity);
        Assert.Equal(new TilePosition(2, 2), respawned.Position);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A respawned NPC can die again and schedule a fresh respawn.</summary>
    [Fact]
    public void Second_death_after_respawn_schedules_a_new_respawn()
    {
        var zone = new SpawnZone(Content());
        var npc = AiTestKit.AddNpc(zone.World, zone.Spatial, 1, new TilePosition(2, 2), AiTestKit.AggressiveNpc);

        using (var write = zone.World.Write<VitalPools>(npc))
        {
            write.Value = zone.World.Read<VitalPools>(npc) with { Hp = 0 };
        }

        using (var write = zone.World.Write<NpcState>(npc))
        {
            write.Value = zone.World.Read<NpcState>(npc) with { RespawnTick = 5 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 5);
        Assert.Equal(20, zone.World.Read<VitalPools>(npc).Hp);

        using (var write = zone.World.Write<VitalPools>(npc))
        {
            write.Value = zone.World.Read<VitalPools>(npc) with { Hp = 0 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 10);

        var scheduled = zone.World.Read<NpcState>(npc).RespawnTick;
        Assert.Equal(10 + (2 * 30), scheduled);

        zone.RunPhase(SystemPhase.PostSimulation, scheduled);

        Assert.Equal(20, zone.World.Read<VitalPools>(npc).Hp);
        Assert.Equal(0, zone.World.Read<NpcState>(npc).RespawnTick);
    }

    /// <summary>The player death ledger is never consumed by the NPC respawn system.</summary>
    [Fact]
    public void Player_spawn_ledger_is_skipped()
    {
        var zone = new SpawnZone(Content());
        var player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 1, new TilePosition(1, 1), hp: 0);
        zone.World.Add(player, new Spawn(default, new TilePosition(1, 1), 0, 9));

        var context = zone.Context(9);
        new NpcRespawnSystem().Execute(in context);

        Assert.Equal(9, zone.World.Read<Spawn>(player).RespawnAtTick);
        Assert.Equal(0, zone.World.Read<VitalPools>(player).Hp);
    }

    private static ContentSnapshot Content(params NpcPlacement[] placements) =>
        AiTestKit.NewContent(placements: [.. placements]);

    private static ContentSnapshot Content(NpcPlacement placement, Func<TilePosition, bool> blocked) =>
        AiTestKit.NewContent(blocked, [placement]);

    private static ContentSnapshot Content(Func<TilePosition, bool> blocked) => AiTestKit.NewContent(blocked);
}

/// <summary>One spawn lifecycle fixture: movement, combat transition, death, respawn, and placement spawning.</summary>
internal sealed class SpawnZone
{
    /// <summary>Creates the fixture.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="groundDespawnTicks">The ground-stack lifetime used by the fixture.</param>
    internal SpawnZone(ContentSnapshot content, int groundDespawnTicks = GroundItemSystem.DefaultDespawnTicks)
    {
        Content = content;
        World = AiTestKit.NewWorld();
        Spatial = new ZoneSpatialIndex();
        Boundary = new BuffersPhaseBoundary(World);
        Random = new ZoneRandomStreams(AiTestKit.WorldSeed, AiTestKit.Zone);

        ISystem[] systems =
        [
            new AggroSystem(),
            new NpcBrainSystem(),
            new MovementSystem(),
            new CombatSystem(),
            new VitalsRegenSystem(),
            new InventorySystem(),
            new EquipmentSystem(),
            new LevelingSystem(),
            new DeathSystem(),
            new NpcRespawnSystem(),
            Spawner,
            new GroundItemSystem(despawnTicks: groundDespawnTicks),
            new ChatSystem(),
        ];

        var descriptors = new SystemDescriptor[systems.Length];
        for (var index = 0; index < systems.Length; index++)
        {
            descriptors[index] = SystemDescriptor.FromInstance(systems[index]);
        }

        Graph = SystemGraph.Build(World.Components, descriptors, Boundary);
    }

    /// <summary>The placement spawner of the fixture, for its due-placement counter.</summary>
    internal NpcSpawnSystem Spawner { get; } = new();

    /// <summary>The pinned content snapshot.</summary>
    internal ContentSnapshot Content { get; private set; }

    /// <summary>Replaces the content snapshot pinned for the following ticks.</summary>
    /// <param name="content">The new immutable content snapshot.</param>
    internal void SwapContent(ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Content = content;
    }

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

    /// <summary>Gets every live NPC handle in ascending handle order.</summary>
    internal EntityHandle[] Npcs()
    {
        var handles = new List<EntityHandle>();
        foreach (var handle in World.Query<NpcState>())
        {
            handles.Add(handle);
        }

        return [.. handles];
    }

    /// <summary>Gets every live ground stack handle in ascending handle order.</summary>
    internal EntityHandle[] Grounds()
    {
        var handles = new List<EntityHandle>();
        foreach (var handle in World.Query<GroundItem>())
        {
            handles.Add(handle);
        }

        return [.. handles];
    }

    /// <summary>Creates one ground stack directly and indexes it as non-collidable.</summary>
    internal EntityHandle AddGroundItem(
        int key,
        TilePosition tile,
        ContentId<ItemDefinition> item,
        int amount,
        long despawnTick = 0
    )
    {
        var handle = World.Create(AiTestKit.Key(key));
        var position = new Position(AiTestKit.Map, tile.ToWorldCenter(), Direction.Down);

        World.Add(handle, position);
        World.Add(handle, new GroundItem(item, amount, despawnTick));
        Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Runs one phase at a tick.</summary>
    internal void RunPhase(SystemPhase phase, long tick)
    {
        var context = Context(tick);
        Graph.ExecutePhase(phase, in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Runs every phase of one tick.</summary>
    internal void RunTick(long tick)
    {
        var context = Context(tick);
        Graph.Execute(in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Reads the events the last completed phase emitted.</summary>
    internal ReadOnlySpan<T> Events<T>()
        where T : struct => Boundary.Events.Read<T>();

    /// <summary>Builds the tick context shared by the systems of one tick.</summary>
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
}
