using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Movement.Steps;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.Ai;
using CryBits.Simulation.Systems.Chat;
using CryBits.Simulation.Systems.Combat;
using CryBits.Simulation.Systems.Death;
using CryBits.Simulation.Systems.Equipment;
using CryBits.Simulation.Systems.GroundItems;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Systems.Movement;
using CryBits.Simulation.Systems.Progression;
using CryBits.Simulation.Systems.Spawning;
using CryBits.Simulation.Systems.Vitals;
using CryBits.Simulation.Tests.Systems.Ai;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Zones;
using System.Collections.Immutable;
using CombatComponent = CryBits.Simulation.Contracts.Components.Combat;
using SpawnComponent = CryBits.Simulation.Contracts.Components.Spawn;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.Spawning;

/// <summary>Verifies deterministic NPC placement spawning and the respawn lifecycle.</summary>
public sealed class NpcSpawningTests
{
    private static readonly TilePosition PlacementTile = new(3, 3);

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
        Assert.Equal(7, zone.World.Read<SpawnComponent>(handle).RespawnSeconds);
        Assert.Equal(AiTestKit.Map, zone.World.Read<SpawnComponent>(handle).SpawnMap);
        Assert.NotNull(zone.Spatial.FindBlockingEntity(AiTestKit.Map, PlacementTile));
        zone.Spatial.Validate(zone.World);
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
            Content(
                new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile),
                blocked: tile => tile == PlacementTile));

        zone.RunTick(0);

        Assert.Empty(zone.Npcs());
    }

    /// <summary>An occupied placement tile defers the spawn until the occupant leaves.</summary>
    [Fact]
    public void Placement_on_an_occupied_tile_spawns_after_the_occupant_leaves()
    {
        var zone = new SpawnZone(Content(new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile)));
        var player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 10, PlacementTile);

        zone.RunTick(0);
        Assert.Empty(zone.Npcs());

        zone.Spatial.Remove(player);
        zone.World.Destroy(player);

        zone.RunTick(1);
        Assert.Single(zone.Npcs());
    }

    /// <summary>A placement authored for another zone is never materialized by this zone.</summary>
    [Fact]
    public void Placement_in_another_zone_is_skipped()
    {
        var content = AiTestKit.NewContent(
            placements: [new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile)],
            includeSecondMap: true,
            secondPlacements: [new NpcPlacement(AiTestKit.WanderNpc, new TilePosition(5, 5))]);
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

        using (var write = zone.World.Write<SpawnComponent>(npc))
        {
            write.Value = zone.World.Read<SpawnComponent>(npc) with { SpawnTile = spawn };
        }

        using (var write = zone.World.Write<NpcState>(npc))
        {
            write.Value = zone.World.Read<NpcState>(npc) with { RespawnTick = 5 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 5);

        Assert.Equal(20, zone.World.Read<VitalsComponent>(npc).Hp);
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
            map: AiTestKit.SecondMap);

        using (var write = zone.World.Write<SpawnComponent>(npc))
        {
            write.Value = new SpawnComponent(AiTestKit.AggressiveNpc, new TilePosition(3, 3), 2, 0, AiTestKit.Map);
        }

        using (var write = zone.World.Write<NpcState>(npc))
        {
            write.Value = zone.World.Read<NpcState>(npc) with { RespawnTick = 5 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 5);

        var position = zone.World.Read<Position>(npc);
        Assert.Equal(AiTestKit.Map, position.Map);
        Assert.Equal(new TilePosition(3, 3), position.Tile);
        Assert.Equal(20, zone.World.Read<VitalsComponent>(npc).Hp);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A warped NPC still owns its placement slot and is not spawned twice.</summary>
    [Fact]
    public void Warped_npc_does_not_duplicate_its_placement()
    {
        var content = AiTestKit.NewContent(
            placements: [new NpcPlacement(AiTestKit.AggressiveNpc, PlacementTile)],
            includeSecondMap: true);
        var zone = new SpawnZone(content);

        zone.RunTick(0);
        var npc = Assert.Single(zone.Npcs());
        var oldPosition = zone.World.Read<Position>(npc);
        var newPosition = oldPosition with { Map = AiTestKit.SecondMap, World = CryBits.Simulation.Movement.Steps.MovementKernel.TileCenter(PlacementTile) };

        using (var write = zone.World.Write<Position>(npc))
        {
            write.Value = newPosition;
        }

        zone.Spatial.Move(npc, oldPosition, newPosition, collidable: true);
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
        zone.World.Add(npc, new ZoneTransfer(
            new ZoneId(Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee")),
            AiTestKit.Map,
            new TilePosition(1, 1),
            TransferState.Committed));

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
            write.Value = PathFollow.Empty.WithPath([Direction.Right]);
        }

        zone.RunPhase(SystemPhase.PostSimulation, 5);

        Assert.Equal(20, zone.World.Read<VitalsComponent>(npc).Hp);
        Assert.Equal(new TilePosition(2, 2), zone.World.Read<Position>(npc).Tile);
        Assert.Equal(0, zone.World.Read<NpcState>(npc).RespawnTick);
        Assert.False(zone.World.Read<Aggro>(npc).HasTarget);
        Assert.False(zone.World.Read<CombatComponent>(npc).HasTarget);
        Assert.True(zone.World.Read<PathFollow>(npc).IsComplete);
        Assert.False(zone.World.Read<ZoneTransfer>(npc).HasTarget);

        var events = zone.Events<EntityRespawnedEvent>();
        var respawned = Assert.Single(events.ToArray());
        Assert.Equal(npc, respawned.Entity);
        Assert.Equal(new TilePosition(2, 2), respawned.Position);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A blocked and occupied spawn tile defers the respawn; the next free tick succeeds.</summary>
    [Fact]
    public void Respawn_on_an_unavailable_tile_is_deferred()
    {
        var spawn = new TilePosition(2, 2);
        var zone = new SpawnZone(
            Content(
                blocked: tile => tile is { X: 2, Y: 1 } or { X: 2, Y: 3 } or { X: 1, Y: 2 } or { X: 3, Y: 2 }));
        var npc = AiTestKit.AddNpc(zone.World, zone.Spatial, 1, new TilePosition(2, 4), AiTestKit.AggressiveNpc, hp: 0);
        var player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 2, spawn);

        using (var write = zone.World.Write<SpawnComponent>(npc))
        {
            write.Value = zone.World.Read<SpawnComponent>(npc) with { SpawnTile = spawn };
        }

        using (var write = zone.World.Write<NpcState>(npc))
        {
            write.Value = zone.World.Read<NpcState>(npc) with { RespawnTick = 5 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 5);

        Assert.Equal(0, zone.World.Read<VitalsComponent>(npc).Hp);
        Assert.Equal(6, zone.World.Read<NpcState>(npc).RespawnTick);

        zone.Spatial.Remove(player);
        zone.World.Destroy(player);
        zone.RunPhase(SystemPhase.PostSimulation, 6);

        Assert.Equal(20, zone.World.Read<VitalsComponent>(npc).Hp);
        Assert.Equal(spawn, zone.World.Read<Position>(npc).Tile);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A respawned NPC can die again and schedule a fresh respawn.</summary>
    [Fact]
    public void Second_death_after_respawn_schedules_a_new_respawn()
    {
        var zone = new SpawnZone(Content());
        var npc = AiTestKit.AddNpc(zone.World, zone.Spatial, 1, new TilePosition(2, 2), AiTestKit.AggressiveNpc);

        using (var write = zone.World.Write<VitalsComponent>(npc))
        {
            write.Value = zone.World.Read<VitalsComponent>(npc) with { Hp = 0 };
        }

        using (var write = zone.World.Write<NpcState>(npc))
        {
            write.Value = zone.World.Read<NpcState>(npc) with { RespawnTick = 5 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 5);
        Assert.Equal(20, zone.World.Read<VitalsComponent>(npc).Hp);

        using (var write = zone.World.Write<VitalsComponent>(npc))
        {
            write.Value = zone.World.Read<VitalsComponent>(npc) with { Hp = 0 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 10);

        var scheduled = zone.World.Read<NpcState>(npc).RespawnTick;
        Assert.Equal(10 + (2 * 30), scheduled);

        zone.RunPhase(SystemPhase.PostSimulation, scheduled);

        Assert.Equal(20, zone.World.Read<VitalsComponent>(npc).Hp);
        Assert.Equal(0, zone.World.Read<NpcState>(npc).RespawnTick);
    }

    /// <summary>The player death ledger is never consumed by the NPC respawn system.</summary>
    [Fact]
    public void Player_spawn_ledger_is_skipped()
    {
        var zone = new SpawnZone(Content());
        var player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 1, new TilePosition(1, 1), hp: 0);
        zone.World.Add(player, new SpawnComponent(default, new TilePosition(1, 1), 0, 9));

        var context = zone.Context(9);
        new NpcRespawnSystem().Execute(in context);

        Assert.Equal(9, zone.World.Read<SpawnComponent>(player).RespawnAtTick);
        Assert.Equal(0, zone.World.Read<VitalsComponent>(player).Hp);
    }

    private static CryBits.Content.Catalogs.ContentSnapshot Content(
        params NpcPlacement[] placements) =>
        AiTestKit.NewContent(placements: [.. placements]);

    private static CryBits.Content.Catalogs.ContentSnapshot Content(
        NpcPlacement placement,
        Func<TilePosition, bool> blocked) =>
        AiTestKit.NewContent(blocked, [placement]);

    private static CryBits.Content.Catalogs.ContentSnapshot Content(Func<TilePosition, bool> blocked) =>
        AiTestKit.NewContent(blocked);
}

/// <summary>One spawn lifecycle fixture: movement, combat transition, death, respawn, and placement spawning.</summary>
internal sealed class SpawnZone
{
    /// <summary>Creates the fixture.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="groundDespawnTicks">The ground-stack lifetime used by the fixture.</param>
    internal SpawnZone(
        CryBits.Content.Catalogs.ContentSnapshot content,
        int groundDespawnTicks = GroundItemSystem.DefaultDespawnTicks)
    {
        Content = content;
        World = AiTestKit.NewWorld();
        Spatial = new ZoneSpatialIndex();
        Journal = new ReplicationJournal(8);
        Boundary = new BuffersPhaseBoundary(World);
        Random = new ZoneRandomStreams(AiTestKit.WorldSeed, AiTestKit.Zone);

        ISystem[] systems =
        [
            new NpcPathSystem(),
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
            new NpcSpawnSystem(),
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

    /// <summary>The pinned content snapshot.</summary>
    internal CryBits.Content.Catalogs.ContentSnapshot Content { get; }

    /// <summary>The world the systems mutate.</summary>
    internal World World { get; }

    /// <summary>The zone spatial index.</summary>
    internal ZoneSpatialIndex Spatial { get; }

    /// <summary>The replication journal.</summary>
    internal ReplicationJournal Journal { get; }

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
        long despawnTick = 0)
    {
        var handle = World.Create(AiTestKit.Key(key));
        var position = new Position(AiTestKit.Map, tile, MovementKernel.TileCenter(tile), Direction.Down);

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
            new TickContext(
                new Tick(tick),
                new TickRate(30),
                CoreSystemTestKit.Revision,
                CoreSystemTestKit.WorldSeed),
            Spatial,
            Journal,
            Random,
            Boundary.Commands,
            Boundary.Events,
            Boundary.Structural);
}
