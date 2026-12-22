using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Paths;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Ai;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.Ai;

/// <summary>Verifies deterministic aggro selection and drop rules.</summary>
public sealed class AggroSystemTests
{
    /// <summary>The closest living player of the map wins.</summary>
    [Fact]
    public void Selects_the_nearest_player()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), AiTestKit.AggressiveNpc);
        var far = AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 1));
        var near = AiTestKit.AddPlayer(zone, 3, new TilePosition(4, 2));

        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(near, zone.World.Read<Aggro>(npc).Target);
        Assert.NotEqual(far, zone.World.Read<Aggro>(npc).Target);
    }

    /// <summary>An exact distance tie is broken by the ascending handle index, not by key order.</summary>
    [Fact]
    public void Tie_breaks_on_the_handle_index()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), AiTestKit.AggressiveNpc);

        // Equal distance; the first-created player has the lower handle but the higher key.
        var earlier = AiTestKit.AddPlayer(zone, 9, new TilePosition(4, 2));
        var later = AiTestKit.AddPlayer(zone, 3, new TilePosition(2, 4));

        Assert.True(zone.World.Entities.Key(later).CompareTo(zone.World.Entities.Key(earlier)) < 0);

        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(earlier, zone.World.Read<Aggro>(npc).Target);
    }

    /// <summary>A stable target does not rewrite the aggro component on later ticks.</summary>
    [Fact]
    public void Aggro_revision_is_stable_while_the_target_is_stable()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), AiTestKit.AggressiveNpc);
        AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 5));

        zone.RunPhase(SystemPhase.Simulation, 1);

        var aggro = zone.World.Read<Aggro>(npc);
        var revision = zone.World.Components.Get<Aggro>().Revision(npc);

        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.Equal(aggro, zone.World.Read<Aggro>(npc));
        Assert.Equal(revision, zone.World.Components.Get<Aggro>().Revision(npc));
    }

    /// <summary>A target beyond the aggro range is dropped.</summary>
    [Fact]
    public void Drops_a_target_out_of_range()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(7, 7), AiTestKit.AggressiveNpc);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(0, 0));

        using (var write = zone.World.Write<Aggro>(npc))
        {
            write.Value = new Aggro(player, 1, 0);
        }

        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.False(zone.World.Read<Aggro>(npc).HasTarget);
    }

    /// <summary>A dead target is dropped.</summary>
    [Fact]
    public void Drops_a_dead_target()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), AiTestKit.AggressiveNpc);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 5), hp: 0);

        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.False(zone.World.Read<Aggro>(npc).HasTarget);
    }

    /// <summary>A target that has committed to a zone transfer is dropped.</summary>
    [Fact]
    public void Drops_a_target_that_is_transferring()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), AiTestKit.AggressiveNpc);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 5));

        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal(player, zone.World.Read<Aggro>(npc).Target);

        zone.World.Add(
            player,
            new ZoneTransfer(
                new ZoneId(Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee")),
                AiTestKit.Map,
                new TilePosition(1, 1),
                TransferState.Committed));

        zone.RunPhase(SystemPhase.Simulation, 2);

        Assert.False(zone.World.Read<Aggro>(npc).HasTarget);
    }

    /// <summary>Idle and wandering NPCs never acquire a target.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Non_hostile_behaviours_do_not_aggro(int behavior)
    {
        var definition = behavior == 0 ? AiTestKit.IdleNpc : AiTestKit.WanderNpc;
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), definition);
        AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 5));

        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.False(zone.World.Read<Aggro>(npc).HasTarget);
    }
}

/// <summary>Verifies deterministic behaviour selection and bounded path planning.</summary>
public sealed class NpcBrainSystemTests
{
    /// <summary>With nothing in the way the NPC heads straight for its target.</summary>
    [Fact]
    public void Aggressive_npc_plans_towards_its_target()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(1, 1), AiTestKit.AggressiveNpc);
        AiTestKit.AddPlayer(zone, 2, new TilePosition(5, 1));
        var start = zone.World.Read<Position>(npc).World;

        zone.RunGameplay(20);

        var target = new TilePosition(5, 1).ToWorldCenter();
        Assert.True(zone.World.Read<Position>(npc).World.DistanceSquared(target) < start.DistanceSquared(target));
    }

    /// <summary>A target behind a wall with no way round is searched for only now and then.</summary>
    [Fact]
    public void A_failed_path_search_backs_off()
    {
        var zone = new AiZone(AiTestKit.NewContent(blocked: tile => tile.X == 3));
        AiTestKit.AddNpc(zone, 1, new TilePosition(1, 1), AiTestKit.AggressiveNpc);
        AiTestKit.AddPlayer(zone, 2, new TilePosition(5, 1));
        var searches = 0;

        for (var tick = 1; tick <= 4 * NpcBrainSystem.FailedPlanRetryInterval; tick++)
        {
            zone.RunGameplay(tick);
            searches += zone.Brain.LastSearchCount;
        }

        Assert.InRange(searches, 1, 5);
    }

    /// <summary>Wandering is a pure function of the seed, the tick, and the spawn.</summary>
    [Fact]
    public void Wander_is_deterministic()
    {
        var first = new AiZone(AiTestKit.NewContent());
        var firstNpc = AiTestKit.AddNpc(first, 1, new TilePosition(4, 4), AiTestKit.WanderNpc);

        var second = new AiZone(AiTestKit.NewContent());
        var secondNpc = AiTestKit.AddNpc(second, 1, new TilePosition(4, 4), AiTestKit.WanderNpc);

        first.RunGameplay(300);
        second.RunGameplay(300);

        var firstMovement = first.World.Read<MovementComponent>(firstNpc);
        var secondMovement = second.World.Read<MovementComponent>(secondNpc);

        Assert.Equal(firstMovement, secondMovement);
        Assert.Equal(first.World.Read<PathFollow>(firstNpc), second.World.Read<PathFollow>(secondNpc));
    }

    /// <summary>A fleeing NPC gets farther from its threat.</summary>
    [Fact]
    public void Flee_steps_away_from_the_target()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), AiTestKit.FleeNpc);
        var player = AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 3));
        var threat = zone.World.Read<Position>(player).World;
        var start = zone.World.Read<Position>(npc).World.DistanceSquared(threat);

        zone.RunGameplay(10);

        Assert.True(zone.World.Read<Position>(npc).World.DistanceSquared(threat) > start);
    }

    /// <summary>An idle NPC never requests a path.</summary>
    [Fact]
    public void Idle_npc_never_plans()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), AiTestKit.IdleNpc);
        AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 5));

        zone.RunGameplay(1);

        Assert.False(zone.World.Read<PathFollow>(npc).Active);
    }
}
