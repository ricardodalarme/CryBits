using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Contracts.Components;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Spawning;
using CryBits.Simulation.Tests.Systems.Ai;
using CryBits.Simulation.Zones;
using SpawnComponent = CryBits.Contracts.Components.Spawn;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.Spawning;

/// <summary>Verifies the placement index, owner validation, and deterministic due-placement work.</summary>
public sealed class NpcSpawnIndexTests
{
    /// <summary>A spawned placement is skipped on later ticks without searching the entity table.</summary>
    [Fact]
    public void Spawned_placements_are_no_longer_due()
    {
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements:
                [
                    new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(2, 2)),
                    new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(4, 4)),
                    new NpcPlacement(AiTestKit.WanderNpc, new TilePosition(6, 6)),
                ]));

        zone.RunPhase(SystemPhase.GlobalDomain, 0);

        Assert.Equal(3, zone.Spawner.LastDuePlacementCount);
        Assert.Equal(3, zone.Npcs().Length);

        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);
        Assert.Equal(3, zone.Npcs().Length);
    }

    /// <summary>A blocked placement stays due and is examined again on the next tick.</summary>
    [Fact]
    public void A_blocked_placement_stays_due()
    {
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(2, 2))],
                blocked: tile => tile == new TilePosition(2, 2)));

        zone.RunPhase(SystemPhase.GlobalDomain, 0);
        var first = zone.Spawner.LastDuePlacementCount;
        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(1, first);
        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        Assert.Empty(zone.Npcs());
    }

    /// <summary>A destroyed NPC frees its placement, which spawns again with a fresh deterministic key.</summary>
    [Fact]
    public void Destroying_an_npc_frees_its_placement()
    {
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(3, 3))]));

        zone.RunPhase(SystemPhase.GlobalDomain, 0);
        var first = Assert.Single(zone.Npcs());
        var firstKey = zone.World.Entities.Key(first);

        zone.Spatial.Remove(first);
        Assert.True(zone.World.Destroy(first));
        zone.World.Changes.Clear();

        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        var second = Assert.Single(zone.Npcs());

        Assert.NotEqual(firstKey, zone.World.Entities.Key(second));
        Assert.Equal(new TilePosition(3, 3), zone.World.Read<Position>(second).Tile);
        Assert.Equal(0, zone.World.Read<NpcState>(second).SpawnIndex);
        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>
    /// A destruction after the spawner, followed by a real zone <see cref="ZoneState.EndTick"/> clearing the
    /// change set, still frees the placement on the next tick.
    /// </summary>
    [Fact]
    public void Destroying_a_bound_npc_after_the_spawner_survives_end_tick_clearing_changes()
    {
        var content = AiTestKit.NewContent(
            placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(3, 3))]);
        var zone = new SpawnZone(content);
        var state = new ZoneState(
            AiTestKit.Zone,
            zone.World,
            content,
            zone.Spatial,
            zone.Journal,
            AiTestKit.WorldSeed);

        state.BeginTick(new Tick(0), content);
        var firstContext = zone.Context(0);
        zone.Spawner.Execute(in firstContext);
        state.EndTick();

        var original = Assert.Single(zone.Npcs());
        var originalKey = zone.World.Entities.Key(original);

        state.BeginTick(new Tick(1), content);
        var secondContext = zone.Context(1);
        zone.Spawner.Execute(in secondContext);
        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);

        // A later system destroys the NPC after NpcSpawnSystem ran; EndTick then clears the change set.
        zone.Spatial.Remove(original);
        Assert.True(zone.World.Destroy(original));
        state.EndTick();

        state.BeginTick(new Tick(2), content);
        var thirdContext = zone.Context(2);
        zone.Spawner.Execute(in thirdContext);
        state.EndTick();

        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        var replacement = Assert.Single(zone.Npcs());
        Assert.NotEqual(original, replacement);
        Assert.NotEqual(originalKey, zone.World.Entities.Key(replacement));
        Assert.Equal(new TilePosition(3, 3), zone.World.Read<Position>(replacement).Tile);
        Assert.Equal(0, zone.World.Read<NpcState>(replacement).SpawnIndex);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>Removing NpcState after the spawner frees the placement even when changes were cleared.</summary>
    [Fact]
    public void Removing_NpcState_after_the_spawner_releases_the_placement()
    {
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(3, 3))]));

        zone.RunPhase(SystemPhase.GlobalDomain, 0);
        var original = Assert.Single(zone.Npcs());
        Assert.True(zone.World.Remove<NpcState>(original));
        zone.World.Changes.Clear();

        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        var replacement = Assert.Single(zone.Npcs());
        Assert.NotEqual(original, replacement);
        Assert.True(zone.World.Entities.IsAlive(original));
        Assert.False(zone.World.Has<NpcState>(original));
        Assert.Equal(new TilePosition(3, 3), zone.World.Read<Position>(replacement).Tile);
        Assert.Equal(0, zone.World.Read<NpcState>(replacement).SpawnIndex);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>Removing Spawn after the spawner frees the placement even when changes were cleared.</summary>
    [Fact]
    public void Removing_Spawn_after_the_spawner_releases_the_placement()
    {
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(3, 3))]));

        zone.RunPhase(SystemPhase.GlobalDomain, 0);
        var original = Assert.Single(zone.Npcs());
        Assert.True(zone.World.Remove<SpawnComponent>(original));
        zone.World.Changes.Clear();

        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        var replacement = Assert.Single(zone.Npcs(), handle => handle != original);
        Assert.True(zone.World.Entities.IsAlive(original));
        Assert.False(zone.World.Has<SpawnComponent>(original));
        Assert.True(zone.World.Has<NpcState>(replacement));
        Assert.True(zone.World.Has<SpawnComponent>(replacement));
        Assert.Equal(new TilePosition(3, 3), zone.World.Read<Position>(replacement).Tile);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A dead placement NPC keeps its slot and respawns as the same entity without a duplicate.</summary>
    [Fact]
    public void A_dead_npc_keeps_its_placement_until_it_respawns()
    {
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(3, 3), respawnSeconds: 0)]));

        zone.RunTick(0);
        var npc = Assert.Single(zone.Npcs());

        using (var write = zone.World.Write<VitalsComponent>(npc))
        {
            write.Value = zone.World.Read<VitalsComponent>(npc) with { Hp = 0 };
        }

        zone.RunTick(1);

        Assert.Single(zone.Npcs());
        Assert.True(zone.World.Read<VitalsComponent>(npc).IsDead);
        Assert.True(zone.World.Read<NpcState>(npc).RespawnTick > 0);

        zone.RunTick(2);

        Assert.Equal(npc, Assert.Single(zone.Npcs()));
        Assert.False(zone.World.Read<VitalsComponent>(npc).IsDead);
        Assert.Equal(0, zone.World.Read<NpcState>(npc).RespawnTick);
        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A matching entity already in the zone owns its placement when the index is first built.</summary>
    [Fact]
    public void An_existing_matching_npc_is_indexed_on_the_first_tick()
    {
        var content = AiTestKit.NewContent(
            placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(3, 3))]);
        var zone = new SpawnZone(content);
        var existing = AiTestKit.AddNpc(zone.World, zone.Spatial, 1, new TilePosition(3, 3), AiTestKit.AggressiveNpc);
        using (var write = zone.World.Write<SpawnComponent>(existing))
        {
            write.Value = zone.World.Read<SpawnComponent>(existing) with { SpawnMap = AiTestKit.Map };
        }

        zone.RunPhase(SystemPhase.GlobalDomain, 0);

        Assert.Equal(existing, Assert.Single(zone.Npcs()));
        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);
    }

    /// <summary>A content swap rebuilds the index and spawns only the newly added placement.</summary>
    [Fact]
    public void Content_swap_rebuilds_the_index_without_duplicating_matching_npcs()
    {
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(2, 2))]));

        zone.RunPhase(SystemPhase.GlobalDomain, 0);
        var existing = Assert.Single(zone.Npcs());
        zone.World.Changes.Clear();

        zone.SwapContent(
            AiTestKit.NewContent(
                placements:
                [
                    new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(2, 2)),
                    new NpcPlacement(AiTestKit.WanderNpc, new TilePosition(4, 4)),
                ]));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        var npcs = zone.Npcs();
        Assert.Equal(2, npcs.Length);
        Assert.Contains(existing, npcs);
        Assert.Contains(
            npcs,
            handle => zone.World.Read<NpcState>(handle).Definition.Equals(AiTestKit.WanderNpc));
        Assert.Equal(0, zone.World.Read<NpcState>(existing).SpawnIndex);

        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);
        Assert.Equal(2, zone.Npcs().Length);
    }

    /// <summary>Two maps of one zone may both use placement index zero without sharing a slot.</summary>
    [Fact]
    public void Placements_on_two_maps_of_one_zone_keep_separate_slots()
    {
        var content = AiTestKit.NewContent(
            placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(2, 2))],
            includeSecondMap: true,
            secondPlacements: [new NpcPlacement(AiTestKit.WanderNpc, new TilePosition(5, 5))],
            secondMapZone: AiTestKit.Zone);
        var zone = new SpawnZone(content);

        zone.RunPhase(SystemPhase.GlobalDomain, 0);

        var npcs = zone.Npcs();
        Assert.Equal(2, npcs.Length);
        var firstMap = Assert.Single(npcs, handle => zone.World.Read<Position>(handle).Map == AiTestKit.Map);
        var secondMap = Assert.Single(npcs, handle => zone.World.Read<Position>(handle).Map == AiTestKit.SecondMap);
        Assert.Equal(0, zone.World.Read<NpcState>(firstMap).SpawnIndex);
        Assert.Equal(0, zone.World.Read<NpcState>(secondMap).SpawnIndex);
        Assert.NotEqual(zone.World.Entities.Key(firstMap), zone.World.Entities.Key(secondMap));

        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);

        zone.Spatial.Remove(secondMap);
        Assert.True(zone.World.Destroy(secondMap));
        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        Assert.Contains(firstMap, zone.Npcs());
        var respawned = Assert.Single(zone.Npcs(), handle => handle != firstMap);
        Assert.NotEqual(secondMap, respawned);
        Assert.Equal(AiTestKit.SecondMap, zone.World.Read<Position>(respawned).Map);
        Assert.Equal(new TilePosition(5, 5), zone.World.Read<Position>(respawned).Tile);
        Assert.Equal(AiTestKit.WanderNpc, zone.World.Read<NpcState>(respawned).Definition);
        Assert.Equal(2, zone.Npcs().Length);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>Duplicate matching entities keep one deterministic owner and never spawn another NPC.</summary>
    [Fact]
    public void Duplicate_matching_entities_keep_one_owner_and_never_spawn_another()
    {
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(3, 3))]));
        var first = AiTestKit.AddNpc(zone.World, zone.Spatial, 1, new TilePosition(3, 3), AiTestKit.AggressiveNpc);
        var second = AiTestKit.AddNpc(zone.World, zone.Spatial, 2, new TilePosition(3, 3), AiTestKit.AggressiveNpc);

        zone.RunPhase(SystemPhase.GlobalDomain, 0);

        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);
        Assert.Equal(2, zone.Npcs().Length);
        Assert.Contains(first, zone.Npcs());
        Assert.Contains(second, zone.Npcs());

        // The later handle is the duplicate; destroying it must not free the placement.
        zone.Spatial.Remove(second);
        Assert.True(zone.World.Destroy(second));
        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);
        Assert.Equal(first, Assert.Single(zone.Npcs()));

        // Destroying the retained owner frees the placement and respawns exactly one replacement.
        zone.Spatial.Remove(first);
        Assert.True(zone.World.Destroy(first));
        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        var replacement = Assert.Single(zone.Npcs());
        Assert.NotEqual(first, replacement);
        Assert.NotEqual(second, replacement);
        Assert.Equal(new TilePosition(3, 3), zone.World.Read<Position>(replacement).Tile);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A fresh world rebuilds the placement index instead of keeping stale handles.</summary>
    [Fact]
    public void A_replaced_world_rebuilds_the_index()
    {
        var content = AiTestKit.NewContent(
            placements: [new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(3, 3))]);
        var spawner = new NpcSpawnSystem();

        var first = new SpawnZone(content);
        var firstContext = first.Context(0);
        spawner.Execute(in firstContext);
        Assert.Single(first.Npcs());

        var second = new SpawnZone(content);
        var secondContext = second.Context(0);
        spawner.Execute(in secondContext);

        Assert.Equal(1, spawner.LastDuePlacementCount);
        Assert.Single(second.Npcs());
        second.Spatial.Validate(second.World);
    }

    /// <summary>Among many spawned placements, freeing one makes exactly one placement due.</summary>
    [Fact]
    public void A_single_freed_placement_is_the_only_due_work_among_many()
    {
        var placements = ManyPlacements(2000);
        var zone = new SpawnZone(AiTestKit.NewContent(placements: [.. placements]));

        zone.RunPhase(SystemPhase.GlobalDomain, 0);
        Assert.Equal(2000, zone.Spawner.LastDuePlacementCount);
        Assert.Equal(2000, zone.Npcs().Length);

        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);

        var victim = zone.Npcs()[1000];
        zone.Spatial.Remove(victim);
        Assert.True(zone.World.Destroy(victim));
        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        var npcs = zone.Npcs();
        Assert.Equal(2000, npcs.Length);
        Assert.DoesNotContain(victim, npcs);

        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 3);
        Assert.Equal(0, zone.Spawner.LastDuePlacementCount);
    }

    /// <summary>Among many spawned placements, one blocked placement is the only due work after spawning.</summary>
    [Fact]
    public void A_blocked_placement_among_many_is_the_only_due_work()
    {
        var blocked = new TilePosition(7, 7);
        var placements = ManyPlacementsWithOneBlocked(2000, blocked);
        var zone = new SpawnZone(
            AiTestKit.NewContent(
                placements: [.. placements],
                blocked: tile => tile == blocked));

        zone.RunPhase(SystemPhase.GlobalDomain, 0);
        Assert.Equal(2000, zone.Spawner.LastDuePlacementCount);
        Assert.Equal(1999, zone.Npcs().Length);

        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
        Assert.Equal(1999, zone.Npcs().Length);

        zone.World.Changes.Clear();
        zone.RunPhase(SystemPhase.GlobalDomain, 2);
        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
    }

    /// <summary>Builds many placements over the eight-by-eight map.</summary>
    private static NpcPlacement[] ManyPlacements(int count)
    {
        var placements = new NpcPlacement[count];
        for (var index = 0; index < count; index++)
        {
            placements[index] = new NpcPlacement(
                AiTestKit.AggressiveNpc,
                new TilePosition(index % 8, (index / 8) % 8));
        }

        return placements;
    }

    /// <summary>Builds placements where only the first one sits on the blocked tile.</summary>
    private static NpcPlacement[] ManyPlacementsWithOneBlocked(int count, TilePosition blocked)
    {
        var placements = new NpcPlacement[count];
        placements[0] = new NpcPlacement(AiTestKit.AggressiveNpc, blocked);
        for (var index = 1; index < count; index++)
        {
            var slot = (index - 1) % 63;
            var x = slot % 8;
            var y = slot / 8;
            placements[index] = new NpcPlacement(AiTestKit.AggressiveNpc, new TilePosition(x, y));
        }

        return placements;
    }
}
