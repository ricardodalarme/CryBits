using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Contracts.Movement.Free;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Movement;
using MovementComponent = CryBits.Contracts.Components.Movement;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.Core;

/// <summary>The rules of player movement that a hostile or lagging client must not break.</summary>
public sealed class MovementSystemTests
{
    private static readonly byte East = Heading.FromVector(1, 0).Value;

    /// <summary>Sending many inputs in one tick never moves a character faster than its speed.</summary>
    [Fact]
    public void A_flood_of_move_commands_never_exceeds_the_speed()
    {
        var zone = Zone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        var speed = zone.Content.Rules.Movement.RunUnitsPerTick;
        uint sequence = 1;

        for (var tick = 1; tick <= 20; tick++)
        {
            var before = Where(zone, player);
            for (var i = 0; i < 40; i++)
            {
                zone.AddCommand(new MoveCommand(player, sequence++, East, MovementMode.Run));
            }

            zone.RunPhase(SystemPhase.Simulation, tick);

            Assert.InRange(Where(zone, player).X - before.X, 0, speed);
        }
    }

    /// <summary>A missing input is covered for a few ticks, then the character stands.</summary>
    [Fact]
    public void Coasting_stops_after_the_last_input_is_stale()
    {
        var zone = Zone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        zone.AddCommand(new MoveCommand(player, 1, East, MovementMode.Walk));
        var moves = 0;

        for (var tick = 1; tick <= 20; tick++)
        {
            var before = Where(zone, player);
            zone.RunPhase(SystemPhase.Simulation, tick);
            moves += Where(zone, player) == before ? 0 : 1;
        }

        Assert.Equal(1 + MovementSystem.MaxCoastTicks, moves);
        Assert.False(zone.World.Read<MovementComponent>(player).Moving);
    }

    /// <summary>A character that dies stops, and the inputs its client keeps sending raise no error.</summary>
    [Fact]
    public void Dead_actors_do_not_move()
    {
        var zone = Zone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(1, 1));
        zone.AddCommand(new MoveCommand(player, 1, East, MovementMode.Walk));
        zone.RunPhase(SystemPhase.Simulation, 1);
        using (var write = zone.World.Write<VitalsComponent>(player))
        {
            write.Value = write.Value with { Hp = 0 };
        }

        var before = Where(zone, player);
        for (uint tick = 2; tick <= 10; tick++)
        {
            // Standing still and a held key, as the client sends one or the other every tick.
            zone.AddCommand(new MoveCommand(player, tick, tick % 2 == 0 ? default : East, MovementMode.Walk));
            zone.RunPhase(SystemPhase.Simulation, tick);

            Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
        }

        Assert.Equal(before, Where(zone, player));
        Assert.False(zone.World.Read<MovementComponent>(player).Moving);
    }

    /// <summary>Arriving on a warp tile that leads back does not bounce the character.</summary>
    [Fact]
    public void A_warp_happens_once()
    {
        var door = new TilePosition(3, 1);
        var zone = CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent(
            includeWarpMap: true,
            warps: [new WarpEdge(door, new WarpTarget(CoreSystemTestKit.WarpMap, door, Direction.Right))],
            warpsBack: [new WarpEdge(door, new WarpTarget(CoreSystemTestKit.Map, door, Direction.Left))]));
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 1));
        var warps = 0;

        for (var tick = 1; tick <= 40; tick++)
        {
            // Walk into the door, then stand on the far side of it.
            if (warps == 0)
            {
                zone.AddCommand(new MoveCommand(player, (uint)tick, East, MovementMode.Walk));
            }

            zone.RunPhase(SystemPhase.Simulation, tick);
            warps += zone.Events<EntityWarpedEvent>().Length;
        }

        Assert.Equal(1, warps);
        Assert.Equal(CoreSystemTestKit.WarpMap, zone.World.Read<Position>(player).Map);
    }

    private static CoreZone Zone() => CoreSystemTestKit.NewZone(CoreSystemTestKit.NewContent());

    private static WorldPosition Where(CoreZone zone, EntityHandle handle) => zone.World.Read<Position>(handle).World;
}
