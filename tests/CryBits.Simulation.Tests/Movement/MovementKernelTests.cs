using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Movement.Steps;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Simulation.Tests.Motion;

/// <summary>Verifies the deterministic tile stepping kernel.</summary>
public sealed class MovementKernelTests
{
    private static readonly MapId OtherMap = new(Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa"));

    private static MovementRules Rules => new(64, 128, 3, 2);

    private static readonly Direction[] Cardinals =
    [
        Direction.Up,
        Direction.Right,
        Direction.Down,
        Direction.Left,
    ];

    /// <summary>Tile centres are the tile origin plus half a tile, for positive and negative tiles.</summary>
    [Theory]
    [InlineData(0, 0, 512, 512)]
    [InlineData(1, 2, 1536, 2560)]
    [InlineData(-1, -1, -512, -512)]
    [InlineData(-3, -2, -2560, -1536)]
    [InlineData(-1, 4, -512, 4608)]
    public void Tile_centres_are_exact(int tileX, int tileY, int worldX, int worldY)
    {
        var centre = MovementKernel.TileCenter(new TilePosition(tileX, tileY));

        Assert.Equal(new WorldPosition(worldX, worldY), centre);
        Assert.Equal(new TilePosition(tileX, tileY), centre.ToTile());
    }

    /// <summary>A walk step commits the adjacent tile centre at the walking speed.</summary>
    [Fact]
    public void Start_commits_the_adjacent_centre_at_the_walking_speed()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var position = At(map, 1, 1);

        var result = MovementKernel.Start(
            position,
            default,
            Direction.Right,
            MovementMode.Walk,
            map,
            Rules);

        Assert.True(result.Started);
        Assert.Equal(MovementStartFailure.None, result.Reason);
        Assert.Equal(position, result.Position);

        var movement = result.Movement;
        Assert.True(movement.Moving);
        Assert.Equal(new TilePosition(2, 1), movement.Destination);
        Assert.Equal(new TilePosition(2, 1).ToWorldCenter(), movement.Target);
        Assert.Equal(Direction.Right, movement.Direction);
        Assert.Equal(MovementMode.Walk, movement.Mode);
        Assert.Equal(64, movement.SpeedUnitsPerTick);
    }

    /// <summary>A run step uses the running speed.</summary>
    [Fact]
    public void Start_uses_the_running_speed()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));

        var result = MovementKernel.Start(
            At(map, 1, 1),
            default,
            Direction.Down,
            MovementMode.Run,
            map,
            Rules);

        Assert.True(result.Started);
        Assert.Equal(MovementMode.Run, result.Movement.Mode);
        Assert.Equal(128, result.Movement.SpeedUnitsPerTick);
        Assert.Equal(new TilePosition(1, 2).ToWorldCenter(), result.Movement.Target);
    }

    /// <summary>A walking step takes sixteen ticks and lands exactly on the destination centre.</summary>
    [Fact]
    public void Walk_crosses_a_tile_in_sixteen_ticks_without_overshoot()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var start = MovementKernel.Start(
            At(map, 1, 1),
            default,
            Direction.Right,
            MovementMode.Walk,
            map,
            Rules);

        var position = start.Position;
        var movement = start.Movement;
        var target = movement.Target;
        var lastX = position.World.X;

        for (var tick = 1; tick <= 15; tick++)
        {
            var step = MovementKernel.Advance(position, movement, Rules);
            position = step.Position;
            movement = step.Movement;

            Assert.False(step.Arrived);
            Assert.True(step.Moving);
            Assert.Equal(new TilePosition(1, 1), position.Tile);
            Assert.True(position.World.X > lastX);
            Assert.True(position.World.X < target.X);
            Assert.Equal(1536 + (64 * tick), position.World.X);
            Assert.Equal(1536, position.World.Y);
            lastX = position.World.X;
        }

        var arrival = MovementKernel.Advance(position, movement, Rules);

        Assert.True(arrival.Arrived);
        Assert.False(arrival.Moving);
        Assert.False(arrival.Movement.Moving);
        Assert.Equal(target, arrival.Position.World);
        Assert.Equal(new TilePosition(2, 1), arrival.Position.Tile);
        Assert.Equal(Direction.Right, arrival.Position.Facing);
        Assert.Equal(new TilePosition(2, 1).ToWorldCenter(), arrival.Position.World);
    }

    /// <summary>A running step takes eight ticks.</summary>
    [Fact]
    public void Run_crosses_a_tile_in_eight_ticks()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var start = MovementKernel.Start(
            At(map, 1, 1),
            default,
            Direction.Right,
            MovementMode.Run,
            map,
            Rules);

        var position = start.Position;
        var movement = start.Movement;
        var arrivals = 0;

        for (var tick = 1; tick <= 8; tick++)
        {
            var step = MovementKernel.Advance(position, movement, Rules);
            position = step.Position;
            movement = step.Movement;

            Assert.Equal(tick == 8, step.Arrived);
            if (step.Arrived)
            {
                arrivals++;
            }
        }

        Assert.Equal(1, arrivals);
        Assert.Equal(new TilePosition(2, 1), position.Tile);
        Assert.Equal(1536 + (128 * 8), position.World.X);
    }

    /// <summary>A speed that does not divide the tile snaps to the centre on the final tick.</summary>
    [Fact]
    public void Uneven_speed_snaps_without_overshoot()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var rules = new MovementRules(100, 200, 3, 2);
        var start = MovementKernel.Start(
            At(map, 0, 0),
            default,
            Direction.Right,
            MovementMode.Walk,
            map,
            rules);

        var position = start.Position;
        var movement = start.Movement;
        var target = movement.Target;
        var previousX = position.World.X;

        for (var tick = 0; tick < 10; tick++)
        {
            var step = MovementKernel.Advance(position, movement, rules);
            position = step.Position;
            movement = step.Movement;

            Assert.False(step.Arrived);
            Assert.True(position.World.X > previousX);
            Assert.True(position.World.X < target.X);
            previousX = position.World.X;
        }

        Assert.Equal(1512, position.World.X);

        var arrival = MovementKernel.Advance(position, movement, rules);

        Assert.True(arrival.Arrived);
        Assert.Equal(target, arrival.Position.World);
        Assert.Equal(1536, arrival.Position.World.X);
    }

    /// <summary>An idle actor is returned unchanged.</summary>
    [Fact]
    public void Advancing_an_idle_actor_is_a_no_op()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var position = At(map, 2, 2);

        var step = MovementKernel.Advance(position, default, Rules);

        Assert.False(step.Arrived);
        Assert.False(step.Warp);
        Assert.False(step.Moving);
        Assert.Equal(position, step.Position);
        Assert.Equal(default, step.Movement);
        Assert.Null(step.WarpTarget);
    }

    /// <summary>Non-cardinal directions are rejected and change nothing.</summary>
    [Theory]
    [InlineData(Direction.None)]
    [InlineData((Direction)99)]
    public void Start_rejects_non_cardinal_directions(Direction direction)
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var position = At(map, 1, 1);

        var result = MovementKernel.Start(position, default, direction, MovementMode.Walk, map, Rules);

        Assert.False(result.Started);
        Assert.Equal(MovementStartFailure.NotCardinal, result.Reason);
        Assert.Equal(position, result.Position);
        Assert.Equal(default, result.Movement);
    }

    /// <summary>An out-of-bounds destination is rejected and changes nothing.</summary>
    [Fact]
    public void Start_rejects_out_of_bounds_destinations()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var position = At(map, 3, 1);

        var result = MovementKernel.Start(position, default, Direction.Right, MovementMode.Walk, map, Rules);

        Assert.False(result.Started);
        Assert.Equal(MovementStartFailure.OutOfBounds, result.Reason);
        Assert.Equal(position, result.Position);
        Assert.Equal(default, result.Movement);
    }

    /// <summary>A blocked destination is rejected and changes nothing.</summary>
    [Fact]
    public void Start_rejects_blocked_destinations()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4), new TilePosition(2, 1));
        var position = At(map, 1, 1);

        var result = MovementKernel.Start(position, default, Direction.Right, MovementMode.Walk, map, Rules);

        Assert.False(result.Started);
        Assert.Equal(MovementStartFailure.Blocked, result.Reason);
        Assert.Equal(position, result.Position);
        Assert.Equal(default, result.Movement);
    }

    /// <summary>Uninitialized rules cannot produce a step.</summary>
    [Fact]
    public void Start_rejects_uninitialized_rules()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var position = At(map, 1, 1);

        var result = MovementKernel.Start(position, default, Direction.Right, MovementMode.Walk, map, default);

        Assert.False(result.Started);
        Assert.Equal(MovementStartFailure.InvalidRules, result.Reason);
        Assert.Equal(position, result.Position);
        Assert.Equal(default, result.Movement);
    }

    /// <summary>A different direction while moving is rejected; the in-flight step is preserved.</summary>
    [Fact]
    public void Start_rejects_a_different_direction_while_moving()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var started = MovementKernel.Start(
            At(map, 1, 1),
            default,
            Direction.Right,
            MovementMode.Walk,
            map,
            Rules);

        var result = MovementKernel.Start(
            started.Position,
            started.Movement,
            Direction.Down,
            MovementMode.Run,
            map,
            Rules);

        Assert.False(result.Started);
        Assert.Equal(MovementStartFailure.AlreadyMoving, result.Reason);
        Assert.Equal(started.Movement, result.Movement);
    }

    /// <summary>The same direction while moving is accepted as buffered input and keeps progress.</summary>
    [Fact]
    public void Start_accepts_the_same_direction_while_moving_and_keeps_progress()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var started = MovementKernel.Start(
            At(map, 1, 1),
            default,
            Direction.Right,
            MovementMode.Walk,
            map,
            Rules);

        var advanced = MovementKernel.Advance(started.Position, started.Movement, Rules);
        var result = MovementKernel.Start(
            advanced.Position,
            advanced.Movement,
            Direction.Right,
            MovementMode.Run,
            map,
            Rules);

        Assert.True(result.Started);
        Assert.Equal(MovementStartFailure.None, result.Reason);
        Assert.Equal(advanced.Movement, result.Movement);
        Assert.Equal(advanced.Position, result.Position);
    }

    /// <summary>Arrival on a warp tile reports the target without teleporting.</summary>
    [Fact]
    public void Arrival_detects_a_warp_without_teleporting()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        var warp = new WarpTarget(OtherMap, new TilePosition(7, 8), Direction.Up);
        map.Warps.Add(new TilePosition(2, 1), warp);

        var start = MovementKernel.Start(
            At(map, 1, 1),
            default,
            Direction.Right,
            MovementMode.Walk,
            map,
            Rules);

        var position = start.Position;
        var movement = start.Movement;
        MovementStepResult step = default;

        for (var tick = 0; tick < 16; tick++)
        {
            step = MovementKernel.Advance(map, position, movement, Rules);
            position = step.Position;
            movement = step.Movement;

            if (tick < 15)
            {
                Assert.False(step.Warp);
                Assert.Null(step.WarpTarget);
            }
        }

        Assert.True(step.Arrived);
        Assert.True(step.Warp);
        Assert.Equal(warp, step.WarpTarget);
        Assert.Equal(new TilePosition(2, 1), position.Tile);
    }

    /// <summary>The tick-local overload never claims a warp.</summary>
    [Fact]
    public void The_tick_local_overload_ignores_warps()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4));
        map.Warps.Add(new TilePosition(1, 1), new WarpTarget(OtherMap, new TilePosition(7, 8), Direction.Up));

        var start = MovementKernel.Start(
            At(map, 1, 1),
            default,
            Direction.Right,
            MovementMode.Walk,
            map,
            Rules);

        var position = start.Position;
        var movement = start.Movement;
        MovementStepResult step = default;

        for (var tick = 0; tick < 16; tick++)
        {
            step = MovementKernel.Advance(position, movement, Rules);
            position = step.Position;
            movement = step.Movement;
        }

        Assert.True(step.Arrived);
        Assert.False(step.Warp);
        Assert.Null(step.WarpTarget);
    }

    /// <summary>CanStep accepts only cardinal, in-bounds, unblocked destinations.</summary>
    [Fact]
    public void CanStep_enforces_cardinality_bounds_and_blocking()
    {
        var map = TestCollisionMap.Create(new TileRect(0, 0, 4, 4), new TilePosition(2, 1));
        var origin = new TilePosition(1, 1);

        Assert.True(MovementKernel.CanStep(map, map.MapId, origin, Direction.Up));
        Assert.False(MovementKernel.CanStep(map, map.MapId, origin, Direction.Right));
        Assert.False(MovementKernel.CanStep(map, map.MapId, origin, Direction.None));
        Assert.False(MovementKernel.CanStep(map, map.MapId, new TilePosition(0, 0), Direction.Left));
        Assert.False(MovementKernel.CanStep(map, OtherMap, origin, Direction.Up));
    }

    /// <summary>Repeated identical steps produce byte-identical state.</summary>
    [Fact]
    public void Stepping_is_deterministic()
    {
        var first = RunScript(seed: 4242);
        var second = RunScript(seed: 4242);

        Assert.Equal(first.Count, second.Count);
        for (var i = 0; i < first.Count; i++)
        {
            Assert.Equal(first[i], second[i]);
        }
    }

    /// <summary>Ten thousand ticks never drift off the tile centres.</summary>
    [Fact]
    public void Ten_thousand_ticks_do_not_drift()
    {
        var map = TestCollisionMap.Create(new TileRect(1, 1, 20, 3));
        var position = At(map, 1, 1);
        var movement = default(MovementComponent);
        var direction = Direction.Right;
        var arrivals = 0;

        for (var tick = 0; tick < 10_000; tick++)
        {
            if (!movement.Moving)
            {
                if (position.Tile.X >= 20)
                {
                    direction = Direction.Left;
                }
                else if (position.Tile.X <= 1)
                {
                    direction = Direction.Right;
                }

                var start = MovementKernel.Start(
                    position,
                    movement,
                    direction,
                    tick % 7 == 0 ? MovementMode.Run : MovementMode.Walk,
                    map,
                    Rules);

                Assert.True(start.Started);
                position = start.Position;
                movement = start.Movement;
            }

            var step = MovementKernel.Advance(position, movement, Rules);
            position = step.Position;
            movement = step.Movement;

            if (step.Arrived)
            {
                arrivals++;
                Assert.Equal(position.Tile.ToWorldCenter(), position.World);
                Assert.Equal(movement.Destination, position.Tile);
                Assert.InRange(position.Tile.X, 1, 20);
                Assert.False(map.IsBlocked(map.MapId, position.Tile));
            }
        }

        Assert.True(arrivals > 500, $"expected many arrivals, saw {arrivals}");
    }

    /// <summary>A seeded random walk stays in bounds and never enters a blocked tile.</summary>
    [Fact]
    public void Seeded_random_walk_stays_in_bounds_and_out_of_blocked_tiles()
    {
        var map = TestCollisionMap.Create(
            new TileRect(-4, -4, 9, 9),
            new TilePosition(0, -2),
            new TilePosition(0, -1),
            new TilePosition(0, 0),
            new TilePosition(0, 1),
            new TilePosition(0, 2),
            new TilePosition(-2, -3),
            new TilePosition(2, 3));

        var random = DeterministicRandom.Create(0x5EED_1234);
        var position = At(map, -4, -4);
        var movement = default(MovementComponent);
        var moves = 0;

        for (var tick = 0; tick < 10_000; tick++)
        {
            if (!movement.Moving)
            {
                var direction = Cardinals[random.NextInt32(Cardinals.Length)];
                var start = MovementKernel.Start(
                    position,
                    movement,
                    direction,
                    MovementMode.Walk,
                    map,
                    Rules);

                if (start.Started)
                {
                    moves++;
                    position = start.Position;
                    movement = start.Movement;
                }
            }

            var step = MovementKernel.Advance(position, movement, Rules);
            position = step.Position;
            movement = step.Movement;

            Assert.True(map.IsInBounds(map.MapId, position.Tile));
            Assert.False(map.IsBlocked(map.MapId, position.Tile));
            Assert.True(map.IsInBounds(map.MapId, position.World.ToTile()));
            Assert.False(map.IsBlocked(map.MapId, position.World.ToTile()));
        }

        Assert.True(moves > 100, $"expected many accepted moves, saw {moves}");
    }

    private static List<(Position Position, MovementComponent Movement)> RunScript(ulong seed)
    {
        var map = TestCollisionMap.Create(new TileRect(-6, -6, 12, 12), new TilePosition(0, 0));
        var random = DeterministicRandom.Create(seed);
        var position = At(map, -6, -6);
        var movement = default(MovementComponent);
        var history = new List<(Position, MovementComponent)>(2048);

        for (var tick = 0; tick < 2_000; tick++)
        {
            if (!movement.Moving)
            {
                var direction = Cardinals[random.NextInt32(Cardinals.Length)];
                var start = MovementKernel.Start(
                    position,
                    movement,
                    direction,
                    random.NextInt32(2) == 0 ? MovementMode.Walk : MovementMode.Run,
                    map,
                    Rules);

                if (start.Started)
                {
                    position = start.Position;
                    movement = start.Movement;
                }
            }

            var step = MovementKernel.Advance(position, movement, Rules);
            position = step.Position;
            movement = step.Movement;
            history.Add((position, movement));
        }

        return history;
    }

    private static Position At(TestCollisionMap map, int tileX, int tileY)
    {
        var tile = new TilePosition(tileX, tileY);
        return new Position(map.MapId, tile, tile.ToWorldCenter(), Direction.Up);
    }
}
