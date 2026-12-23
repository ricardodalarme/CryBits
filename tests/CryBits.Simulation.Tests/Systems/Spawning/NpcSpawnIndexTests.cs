using System.Diagnostics;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Contracts.Components;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Spawning;
using CryBits.Simulation.Tests.Systems.Ai;
using SpawnComponent = CryBits.Contracts.Components.Spawn;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.Spawning;

/// <summary>Verifies the placement index keeps spawned NPCs out of the per-tick scan.</summary>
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

        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        var second = Assert.Single(zone.Npcs());

        Assert.NotEqual(firstKey, zone.World.Entities.Key(second));
        Assert.Equal(new TilePosition(3, 3), zone.World.Read<Position>(second).Tile);
        Assert.Equal(0, zone.World.Read<NpcState>(second).SpawnIndex);
        Assert.Equal(1, zone.Spawner.LastDuePlacementCount);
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

    /// <summary>
    /// After all placements spawn, a tick does no placement work and its time stays flat as the count grows.
    /// </summary>
    /// <remarks>
    /// The full scan cost grew with placements times entities: the same measurement took about 0.9 ms per
    /// tick at 100 placements, 19 ms at 500 and 175 ms at 2000. The indexed system checks no placement and
    /// stays well under a few milliseconds at 2000.
    /// </remarks>
    [Fact]
    public void Steady_state_tick_time_stays_flat_as_placements_grow()
    {
        var small = MeasureSteadyTick(100);
        var medium = MeasureSteadyTick(500);
        var large = MeasureSteadyTick(2000);

        Assert.Equal(0, small.Due);
        Assert.Equal(0, medium.Due);
        Assert.Equal(0, large.Due);
        Assert.True(
            large.PerTickMilliseconds < 5,
            $"Expected a steady tick with 2000 spawned placements to stay under 5 ms, but it took {large.PerTickMilliseconds:F3} ms.");
        Assert.True(
            large.PerTickMilliseconds <= (small.PerTickMilliseconds * 40) + 5,
            $"Steady tick time grew with placement count: {small.PerTickMilliseconds:F3} ms at 100 and {large.PerTickMilliseconds:F3} ms at 2000.");
    }

    /// <summary>Spawns many placements once and measures the work of five steady-state ticks.</summary>
    private static (int Due, double PerTickMilliseconds) MeasureSteadyTick(int count)
    {
        var placements = new NpcPlacement[count];
        for (var index = 0; index < count; index++)
        {
            placements[index] = new NpcPlacement(
                AiTestKit.AggressiveNpc,
                new TilePosition(index % 8, (index / 8) % 8));
        }

        var zone = new SpawnZone(AiTestKit.NewContent(placements: [.. placements]));
        var spawner = new NpcSpawnSystem();

        var initial = zone.Context(0);
        spawner.Execute(in initial);
        Assert.Equal(count, zone.Npcs().Length);
        zone.World.Changes.Clear();

        var due = 0;
        var stopwatch = Stopwatch.StartNew();
        for (var tick = 1; tick <= 5; tick++)
        {
            var context = zone.Context(tick);
            spawner.Execute(in context);
            due = Math.Max(due, spawner.LastDuePlacementCount);
            zone.World.Changes.Clear();
        }

        stopwatch.Stop();
        return (due, stopwatch.Elapsed.TotalMilliseconds / 5);
    }
}
