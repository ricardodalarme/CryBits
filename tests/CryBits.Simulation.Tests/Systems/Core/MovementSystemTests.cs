using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Movement.Steps;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Movement;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Simulation.Tests.Systems.Core;

/// <summary>
/// Fixed-seed scenarios for the authoritative movement system: starts, arrivals, collision, claims,
/// warps, path following, and spatial-index reconciliation.
/// </summary>
public sealed class MovementSystemTests
{
    /// <summary>A step that starts and advances completes on the following tick at the fast test speed.</summary>
    [Fact]
    public void Start_advance_and_arrival_commit_the_destination()
    {
        var zone = Zone(walkSpeed: 1024);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        zone.AddCommand(new MoveCommand(player, 1, Direction.Right, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);

        var moving = zone.World.Read<MovementComponent>(player);
        Assert.True(moving.Moving);
        Assert.Equal(new TilePosition(1, 1), zone.World.Read<Position>(player).Tile);
        Assert.Equal(0, zone.Events<EntityMovedEvent>().Length);

        zone.RunPhase(SystemPhase.Simulation, 1);

        var position = zone.World.Read<Position>(player);
        Assert.Equal(new TilePosition(2, 1), position.Tile);
        Assert.Equal(Direction.Right, position.Facing);
        Assert.False(zone.World.Read<MovementComponent>(player).Moving);

        var moved = zone.Events<EntityMovedEvent>();
        Assert.Equal(1, moved.Length);
        Assert.Equal(new TilePosition(1, 1), moved[0].From);
        Assert.Equal(new TilePosition(2, 1), moved[0].To);
        Assert.Equal(new TilePosition(2, 1), moved[0].World.ToTile());

        Assert.Null(zone.Spatial.FindBlockingEntity(zone.Map, new TilePosition(1, 1)));
        Assert.Equal(player, zone.Spatial.FindBlockingEntity(zone.Map, new TilePosition(2, 1)));
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A statically blocked destination is rejected and leaves the actor untouched.</summary>
    [Fact]
    public void Blocked_destination_is_rejected_without_moving()
    {
        var zone = Zone(walkSpeed: 1024, blocked: tile => tile == new TilePosition(2, 1));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        zone.AddCommand(new MoveCommand(player, 1, Direction.Right, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);

        Assert.False(zone.World.Read<MovementComponent>(player).Moving);
        Assert.Equal(new TilePosition(1, 1), zone.World.Read<Position>(player).Tile);

        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(CommandRejectionReason.InvalidState, rejected[0].Reason);
        Assert.Equal(1U, rejected[0].Sequence);
    }

    /// <summary>Stepping off the map is an out-of-range rejection.</summary>
    [Fact]
    public void Out_of_bounds_destination_is_rejected()
    {
        var zone = Zone(walkSpeed: 1024);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(0, 0));

        zone.AddCommand(new MoveCommand(player, 7, Direction.Left, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);

        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(CommandRejectionReason.OutOfRange, rejected[0].Reason);
        Assert.Equal(new TilePosition(0, 0), zone.World.Read<Position>(player).Tile);
    }

    /// <summary>A command whose actor does not resolve is rejected without touching the world.</summary>
    /// <remarks>
    /// A non-cardinal <see cref="MoveCommand"/> cannot be constructed through the public contract:
    /// the constructor rejects it as a validation failure at ingress. The system still guards the
    /// direction defensively, and the kernel-level rejection is covered by the movement kernel tests.
    /// </remarks>
    [Fact]
    public void Unresolvable_command_actor_is_rejected()
    {
        var zone = Zone(walkSpeed: 1024);
        CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        zone.AddCommand(default(MoveCommand));
        zone.RunPhase(SystemPhase.Simulation, 0);

        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(CommandRejectionReason.UnknownTarget, rejected[0].Reason);
    }

    /// <summary>An arrival on a warp tile is reported but the map identity is left for W4-J.</summary>
    [Fact]
    public void Warp_arrival_is_reported_without_changing_the_map()
    {
        var destination = new WarpTarget(
            CoreSystemTestKit.WarpMap,
            new TilePosition(5, 5),
            Direction.Up);
        var zone = Zone(
            walkSpeed: 1024,
            attributes: tile => tile == new TilePosition(2, 1)
                ? new TileAttribute { Warp = destination }
                : null);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        zone.AddCommand(new MoveCommand(player, 1, Direction.Right, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);
        Assert.Equal(1, ZoneMovement(zone).DestinationClaimCount);

        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal(0, ZoneMovement(zone).DestinationClaimCount);

        var position = zone.World.Read<Position>(player);
        Assert.Equal(CoreSystemTestKit.Map, position.Map);
        Assert.Equal(new TilePosition(2, 1), position.Tile);

        var warped = zone.Events<EntityWarpedEvent>();
        Assert.Equal(1, warped.Length);
        Assert.Equal(CoreSystemTestKit.Map, warped[0].FromMap);
        Assert.Equal(CoreSystemTestKit.WarpMap, warped[0].ToMap);
        Assert.Equal(new TilePosition(5, 5), warped[0].Position);
        Assert.Equal(1, zone.Events<EntityMovedEvent>().Length);
    }

    /// <summary>Two movers cannot claim one destination on the same tick.</summary>
    [Fact]
    public void Second_mover_cannot_claim_the_same_destination()
    {
        var zone = Zone(walkSpeed: 1024);
        var first = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var second = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(1, 3));

        zone.AddCommand(new MoveCommand(first, 1, Direction.Down, MovementMode.Walk));
        zone.AddCommand(new MoveCommand(second, 2, Direction.Up, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);

        Assert.True(zone.World.Read<MovementComponent>(first).Moving);
        Assert.False(zone.World.Read<MovementComponent>(second).Moving);

        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(second, rejected[0].Actor);

        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal(new TilePosition(1, 2), zone.World.Read<Position>(first).Tile);
        Assert.Equal(new TilePosition(1, 3), zone.World.Read<Position>(second).Tile);
        Assert.Equal(first, zone.Spatial.FindBlockingEntity(zone.Map, new TilePosition(1, 2)));
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A full-capacity path is consumed one step per tick and never overflows the component.</summary>
    [Fact]
    public void Path_follow_consumes_a_capacity_path()
    {
        var zone = Zone(walkSpeed: 1024);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        var directions = new Direction[PathFollow.Capacity];
        for (var step = 0; step < directions.Length; step++)
        {
            directions[step] = step % 2 == 0 ? Direction.Right : Direction.Left;
        }

        using (var write = zone.World.Write<PathFollow>(player))
        {
            write.Value = PathFollow.Empty.WithPath(directions);
        }

        zone.RunPhase(SystemPhase.Simulation, 0);
        Assert.True(zone.World.Read<MovementComponent>(player).Moving);
        Assert.Equal(1, zone.World.Read<PathFollow>(player).Index);

        for (var tick = 1L; tick <= PathFollow.Capacity; tick++)
        {
            zone.RunPhase(SystemPhase.Simulation, tick);
        }

        Assert.True(zone.World.Read<PathFollow>(player).IsComplete);
        Assert.False(zone.World.Read<MovementComponent>(player).Moving);
        Assert.Equal(new TilePosition(1, 1), zone.World.Read<Position>(player).Tile);
        Assert.Equal(0, zone.Events<CommandRejectedEvent>().Length);
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>A path whose next step is blocked is cleared and reported.</summary>
    [Fact]
    public void Blocked_path_step_clears_the_path()
    {
        var zone = Zone(walkSpeed: 1024, blocked: tile => tile == new TilePosition(2, 1));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        using (var write = zone.World.Write<PathFollow>(player))
        {
            write.Value = PathFollow.Empty.WithPath([Direction.Right]);
        }

        zone.RunPhase(SystemPhase.Simulation, 0);

        Assert.True(zone.World.Read<PathFollow>(player).IsComplete);
        Assert.False(zone.World.Read<MovementComponent>(player).Moving);

        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(0U, rejected[0].Sequence);
        Assert.Equal(CommandRejectionReason.InvalidState, rejected[0].Reason);
    }

    /// <summary>Multiple arrivals of one tick are emitted in ascending entity-handle order.</summary>
    [Fact]
    public void Arrival_events_follow_handle_order()
    {
        var zone = Zone(walkSpeed: 1024);
        var first = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var second = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(1, 2));

        zone.AddCommand(new MoveCommand(first, 1, Direction.Right, MovementMode.Walk));
        zone.AddCommand(new MoveCommand(second, 2, Direction.Right, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);
        zone.RunPhase(SystemPhase.Simulation, 1);

        var moved = zone.Events<EntityMovedEvent>();
        Assert.Equal(2, moved.Length);
        Assert.Equal(first, moved[0].Entity);
        Assert.Equal(second, moved[1].Entity);
    }

    /// <summary>A dead actor cannot accept a move command.</summary>
    [Fact]
    public void Dead_actor_cannot_move()
    {
        var zone = Zone(walkSpeed: 1024);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1), hp: 0);

        zone.AddCommand(new MoveCommand(player, 1, Direction.Right, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);

        Assert.False(zone.World.Read<MovementComponent>(player).Moving);
        var rejected = zone.Events<CommandRejectedEvent>();
        Assert.Equal(1, rejected.Length);
        Assert.Equal(CommandRejectionReason.InvalidState, rejected[0].Reason);
    }

    /// <summary>Death releases the destination claim so another mover can take the tile.</summary>
    [Fact]
    public void Death_releases_the_destination_claim()
    {
        var zone = Zone(walkSpeed: 1024);
        var first = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var second = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(1, 3));

        zone.AddCommand(new MoveCommand(first, 1, Direction.Down, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);
        Assert.Equal(1, ZoneMovement(zone).DestinationClaimCount);

        using (var write = zone.World.Write<Vitals>(first))
        {
            var vitals = write.Value;
            write.Value = vitals with { Hp = 0 };
        }

        zone.RunPhase(SystemPhase.PostSimulation, 0);
        Assert.False(zone.World.Read<MovementComponent>(first).Moving);

        zone.AddCommand(new MoveCommand(second, 2, Direction.Up, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.True(zone.World.Read<MovementComponent>(second).Moving);
    }

    /// <summary>Destroying a mover releases its destination claim.</summary>
    [Fact]
    public void Destroy_releases_the_destination_claim()
    {
        var zone = Zone(walkSpeed: 1024);
        var first = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var second = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(1, 3));

        zone.AddCommand(new MoveCommand(first, 1, Direction.Down, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);
        Assert.Equal(1, ZoneMovement(zone).DestinationClaimCount);

        zone.World.Destroy(first);
        zone.Spatial.Remove(first);

        zone.AddCommand(new MoveCommand(second, 2, Direction.Up, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.True(zone.World.Read<MovementComponent>(second).Moving);
        Assert.Equal(1, ZoneMovement(zone).DestinationClaimCount);
    }

    /// <summary>A mover whose destination is taken mid-step pauses at its origin instead of stacking.</summary>
    [Fact]
    public void Arrival_conflict_pauses_the_mover_at_its_origin()
    {
        var zone = Zone(walkSpeed: 1024);
        var mover = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));

        zone.AddCommand(new MoveCommand(mover, 1, Direction.Right, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);

        CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 1));

        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(new TilePosition(1, 1), zone.World.Read<Position>(mover).Tile);
        Assert.False(zone.World.Read<MovementComponent>(mover).Moving);
        Assert.Equal(0, zone.Events<EntityMovedEvent>().Length);
        Assert.Equal(1, zone.Events<CommandRejectedEvent>().Length);
        Assert.Equal(mover, zone.Spatial.FindBlockingEntity(zone.Map, new TilePosition(1, 1)));
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>An entity missing from the index is added when its first step completes.</summary>
    [Fact]
    public void Arrival_indexes_an_unindexed_entity()
    {
        var zone = Zone(walkSpeed: 1024);
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        zone.Spatial.Remove(player);

        zone.AddCommand(new MoveCommand(player, 1, Direction.Right, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 0);
        zone.RunPhase(SystemPhase.Simulation, 1);

        Assert.Equal(player, zone.Spatial.FindBlockingEntity(zone.Map, new TilePosition(2, 1)));
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>Gets the movement system instance of a zone fixture.</summary>
    private static MovementSystem ZoneMovement(CoreZone zone)
    {
        for (var i = 0; i < zone.Graph.Systems.Count; i++)
        {
            if (zone.Graph.Systems[i].Instance is MovementSystem movement)
            {
                return movement;
            }
        }

        throw new InvalidOperationException("The zone graph does not contain a MovementSystem.");
    }

    /// <summary>Builds a zone whose movement rules run a tile in one tick.</summary>
    private static CoreZone Zone(
        int walkSpeed,
        Func<TilePosition, bool>? blocked = null,
        Func<TilePosition, TileAttribute?>? attributes = null)
    {
        var rules = CoreSystemTestKit.Rules(
            movement: new MovementRules(walkSpeed, walkSpeed, 3, 2),
            vitals: new VitalsRules(0, 0, 0));
        return CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(rules, blocked, attributes));
    }
}
