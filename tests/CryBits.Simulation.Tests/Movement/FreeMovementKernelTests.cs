using CryBits.Contracts.Movement.Free;
using CryBits.Core.Determinism;
using CryBits.Core.Math;

namespace CryBits.Simulation.Tests.Movement;

public sealed class FreeMovementKernelTests
{
    private const int Tile = WorldUnits.PerTile;
    private static readonly BodyBox Body = new(320, 200);

    // Rows of '#' (wall) and '.' (floor). Everything outside the rows is solid.
    private readonly record struct Grid(string[] Rows) : IWallGrid
    {
        public bool IsSolid(TilePosition tile) =>
            tile.Y < 0
            || tile.Y >= Rows.Length
            || tile.X < 0
            || tile.X >= Rows[tile.Y].Length
            || Rows[tile.Y][tile.X] == '#';
    }

    private static readonly Grid Open = new([.. Enumerable.Repeat(new string('.', 64), 64)]);

    private static WorldPosition Center(int x, int y) => new TilePosition(x, y).ToWorldCenter();

    [Fact]
    public void Every_heading_moves_at_the_same_speed()
    {
        var start = Center(32, 32);
        for (var speed = 1; speed <= 900; speed += 7)
        {
            for (var value = 1; value <= Heading.Count; value++)
            {
                var end = FreeMovementKernel.Move(Open, start, Body, new Heading((byte)value), speed, 0).Position;
                var distance = IntegerMath.Sqrt(end.DistanceSquared(start));
                Assert.InRange(distance, speed - 1, speed + 1);
            }
        }
    }

    [Fact]
    public void Headings_turn_into_vectors_and_back()
    {
        Assert.Equal(Heading.Up, Heading.FromVector(0, -5));
        Assert.Equal(Heading.Left, Heading.FromVector(-5, 0));
        Assert.Equal(Heading.None, Heading.FromVector(0, 0));
        Assert.Equal((0, 0), new Heading(200).Vector);
        for (var value = 1; value <= Heading.Count; value++)
        {
            var heading = new Heading((byte)value);
            var (x, y) = heading.Vector;
            Assert.Equal(heading, Heading.FromVector(x, y));
        }
    }

    [Fact]
    public void A_diagonal_slides_along_a_wall()
    {
        var grid = new Grid(["#####", ".....", "....."]);
        var start = new WorldPosition(Tile + 512, Tile + Body.HalfHeight);

        var result = FreeMovementKernel.Move(grid, start, Body, Heading.FromVector(1, -1), 100, 0);

        Assert.Equal(MoveHits.Y, result.Hits);
        Assert.Equal(new WorldPosition(start.X + 71, start.Y), result.Position);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4000)]
    public void A_body_stops_flush_against_a_wall_at_any_speed(int speed)
    {
        var grid = new Grid(["..#..."]);
        var position = Center(0, 0);
        for (var tick = 0; tick < 2000; tick++)
        {
            position = FreeMovementKernel.Move(grid, position, Body, Heading.Right, speed, 0).Position;
        }

        Assert.Equal((2 * Tile) - Body.HalfWidth, position.X);
    }

    // The gap is row 1. The body starts overlapping the wall above or below it by 150 units.
    [Theory]
    [InlineData(Tile + 50)]
    [InlineData((2 * Tile) - 50)]
    public void A_one_tile_gap_is_entered_without_getting_caught(int y)
    {
        var grid = new Grid(["..#..", ".....", "..#.."]);
        var position = new WorldPosition(512, y);
        for (var tick = 0; tick < 100; tick++)
        {
            position = FreeMovementKernel.Move(grid, position, Body, Heading.Right, 80, 256).Position;
        }

        Assert.Equal((5 * Tile) - Body.HalfWidth, position.X);
    }

    [Fact]
    public void A_vertical_gap_is_nudged_into_too()
    {
        var grid = new Grid(["...", "...", "#.#", "..."]);
        var position = new WorldPosition(Tile + Body.HalfWidth - 150, 512);
        for (var tick = 0; tick < 100; tick++)
        {
            position = FreeMovementKernel.Move(grid, position, Body, Heading.Down, 80, 256).Position;
        }

        Assert.Equal((4 * Tile) - Body.HalfHeight, position.Y);
    }

    [Fact]
    public void A_body_far_from_a_gap_is_not_nudged()
    {
        var grid = new Grid(["..#..", ".....", "..#.."]);
        var position = new WorldPosition((2 * Tile) - Body.HalfWidth, 700);

        var result = FreeMovementKernel.Move(grid, position, Body, Heading.Right, 80, 100);

        Assert.Equal(new MoveResult(position, MoveHits.X), result);
    }

    [Fact]
    public void A_body_inside_a_closed_door_can_walk_out()
    {
        var grid = new Grid([".#."]);
        var inside = Center(1, 0);

        var result = FreeMovementKernel.Move(grid, inside, Body, Heading.Right, 600, 0);

        Assert.Equal(inside.X + 600, result.Position.X);
    }

    [Fact]
    public void Random_walks_never_enter_a_wall_and_are_identical_on_every_system()
    {
        var random = DeterministicRandom.Create(14_01);
        var checksum = 17L;
        for (var map = 0; map < 200; map++)
        {
            var rows = new string[12];
            for (var y = 0; y < rows.Length; y++)
            {
                var row = new char[12];
                for (var x = 0; x < row.Length; x++)
                {
                    row[x] = random.NextBool(1, 4) ? '#' : '.';
                }

                row[1] = y == 1 ? '.' : row[1];
                rows[y] = new string(row);
            }

            var grid = new Grid(rows);
            var body = new BodyBox(1 + random.NextInt32(700), 1 + random.NextInt32(700));
            var position = Center(1, 1);
            if (!FreeMovementKernel.Fits(grid, position, body))
            {
                continue;
            }

            for (var tick = 0; tick < 500; tick++)
            {
                var heading = new Heading((byte)random.NextInt32(Heading.Count + 1));
                var speed = random.NextInt32(tick % 10 == 0 ? 5000 : 300);
                position = FreeMovementKernel
                    .Move(grid, position, body, heading, speed, random.NextInt32(400))
                    .Position;
                Assert.True(FreeMovementKernel.Fits(grid, position, body), $"map {map} tick {tick} at {position}");
                checksum = unchecked((checksum * 31) + (position.X * 100_003L) + position.Y);
            }
        }

        Assert.Equal(-6191851546586133862L, checksum);
    }

    [Fact]
    public void Moving_does_not_allocate()
    {
        var grid = new Grid(["..#..", ".....", "..#.."]);
        var position = new WorldPosition(512, Tile + 50);

        void Walk()
        {
            for (var tick = 0; tick < 1000; tick++)
            {
                position = FreeMovementKernel
                    .Move(grid, position, Body, new Heading((byte)(1 + (tick % 64))), 900, 256)
                    .Position;
            }
        }

        // The same walk first, so what the runtime allocates once is not counted against a move.
        Walk();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Walk();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
