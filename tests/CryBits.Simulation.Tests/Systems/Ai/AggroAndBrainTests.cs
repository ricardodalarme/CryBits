using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Paths;
using CryBits.Simulation.Movement.Steps;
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
    /// <summary>An aggressive NPC plans a route towards its aggro target.</summary>
    [Fact]
    public void Aggressive_npc_plans_towards_its_target()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(1, 1), AiTestKit.AggressiveNpc);
        AiTestKit.AddPlayer(zone, 2, new TilePosition(5, 1));

        zone.RunGameplay(1);

        var path = zone.World.Read<PathFollow>(npc);
        Assert.False(path.IsComplete);
        Assert.True(path.GetStep(0).IsCardinal());
        Assert.Equal(1, DistanceAfterPath(new TilePosition(1, 1), path, new TilePosition(5, 1)));
        Assert.Equal(AiTestKit.Key(2), zone.World.Entities.Key(zone.World.Read<NpcState>(npc).Target));
    }

    /// <summary>Wandering is a pure function of the seed, the tick, and the spawn.</summary>
    [Fact]
    public void Wander_is_deterministic()
    {
        var first = new AiZone(AiTestKit.NewContent());
        var firstNpc = AiTestKit.AddNpc(first, 1, new TilePosition(4, 4), AiTestKit.WanderNpc);

        var second = new AiZone(AiTestKit.NewContent());
        var secondNpc = AiTestKit.AddNpc(second, 1, new TilePosition(4, 4), AiTestKit.WanderNpc);

        first.RunGameplay(5);
        second.RunGameplay(5);

        var firstMovement = first.World.Read<MovementComponent>(firstNpc);
        var secondMovement = second.World.Read<MovementComponent>(secondNpc);

        Assert.True(firstMovement.Moving);
        Assert.Equal(firstMovement, secondMovement);
        Assert.Equal(first.World.Read<PathFollow>(firstNpc), second.World.Read<PathFollow>(secondNpc));
    }

    /// <summary>A fleeing NPC steps away from its aggro target.</summary>
    [Fact]
    public void Flee_steps_away_from_the_target()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), AiTestKit.FleeNpc);
        AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 1));

        zone.RunGameplay(1);

        var path = zone.World.Read<PathFollow>(npc);
        Assert.False(path.IsComplete);
        Assert.Equal(Direction.Down, path.GetStep(0));
    }

    /// <summary>An idle NPC never requests a path.</summary>
    [Fact]
    public void Idle_npc_never_plans()
    {
        var zone = new AiZone(AiTestKit.NewContent());
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(4, 4), AiTestKit.IdleNpc);
        AiTestKit.AddPlayer(zone, 2, new TilePosition(4, 5));

        zone.RunGameplay(1);

        Assert.True(zone.World.Read<PathFollow>(npc).IsComplete);
    }

    /// <summary>A planned route is capped at the path-follow capacity.</summary>
    [Fact]
    public void Planned_path_is_capped()
    {
        var collision = new OpenCollision(width: 200, height: 4);

        var success = NpcPathPlanner.TryPlan(
            collision,
            AiTestKit.Map,
            new TilePosition(0, 0),
            new TilePosition(150, 0),
            EntityHandle.None,
            stackalloc Direction[PathFollow.Capacity],
            out var length,
            out var reason);

        Assert.True(success);
        Assert.Equal(PathFollow.Capacity, length);
        Assert.Equal(PathFailureReason.None, reason);
    }

    /// <summary>A turn queued behind an in-flight step is validated from the step destination.</summary>
    [Fact]
    public void Path_system_checks_the_in_flight_destination()
    {
        var zone = new AiZone(AiTestKit.NewContent(blocked: tile => tile == new TilePosition(3, 3)));
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(2, 2), AiTestKit.IdleNpc);

        using (var write = zone.World.Write<MovementComponent>(npc))
        {
            write.Value = new MovementComponent(
                MovementKernel.TileCenter(new TilePosition(3, 2)),
                new TilePosition(3, 2),
                Direction.Right,
                MovementMode.Walk,
                64,
                Moving: true);
        }

        using (var write = zone.World.Write<PathFollow>(npc))
        {
            write.Value = PathFollow.Empty.WithPath([Direction.Down]);
        }

        zone.RunPhase(SystemPhase.PreSimulation, 1);

        Assert.True(zone.World.Read<PathFollow>(npc).IsComplete);
    }

    /// <summary>A blocked next step is cleared before movement sees the path.</summary>
    [Fact]
    public void Path_system_clears_a_blocked_step()
    {
        var zone = new AiZone(AiTestKit.NewContent(blocked: tile => tile == new TilePosition(2, 4)));
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(1, 4), AiTestKit.IdleNpc);

        using (var write = zone.World.Write<PathFollow>(npc))
        {
            write.Value = PathFollow.Empty.WithPath([Direction.Right]);
        }

        zone.RunPhase(SystemPhase.PreSimulation, 1);

        Assert.True(zone.World.Read<PathFollow>(npc).IsComplete);
    }

    /// <summary>An unreachable aggressive goal leaves the NPC without a route and never throws.</summary>
    [Fact]
    public void Unreachable_aggressive_goal_clears_the_path()
    {
        var zone = new AiZone(AiTestKit.NewContent(blocked: tile => tile.X == 3));
        var npc = AiTestKit.AddNpc(zone, 1, new TilePosition(1, 4), AiTestKit.AggressiveNpc);
        AiTestKit.AddPlayer(zone, 2, new TilePosition(5, 4));

        zone.RunGameplay(1);

        Assert.True(zone.World.Read<PathFollow>(npc).IsComplete);
        Assert.Equal(AiTestKit.Key(2), zone.World.Entities.Key(zone.World.Read<NpcState>(npc).Target));
    }

    /// <summary>Computes the Chebyshev distance from the end of a full planned route to a tile.</summary>
    private static int DistanceAfterPath(TilePosition start, PathFollow path, TilePosition target)
    {
        var tile = start;

        for (var index = 0; index < path.Length; index++)
        {
            tile += path.GetStep(index).Delta();
        }

        var dx = Math.Abs(tile.X - target.X);
        var dy = Math.Abs(tile.Y - target.Y);
        return Math.Max(dx, dy);
    }

    /// <summary>An open collision view used to exercise the path cap without a large map.</summary>
    private sealed class OpenCollision : IMapCollision    {
        private readonly int _width;
        private readonly int _height;

        internal OpenCollision(int width, int height)
        {
            _width = width;
            _height = height;
        }

        public bool IsInBounds(MapId map, TilePosition tile) =>
            tile.X >= 0 && tile.X < _width && tile.Y >= 0 && tile.Y < _height;

        public bool IsBlocked(MapId map, TilePosition tile) =>
            !IsInBounds(map, tile);

        public bool IsBlocked(MapId map, TilePosition tile, EntityHandle ignore) =>
            IsBlocked(map, tile);

        public WarpTarget? GetWarp(MapId map, TilePosition tile) => null;
    }
}
