using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Paths;
using CryBits.Simulation.Tests.Motion;

namespace CryBits.Simulation.Tests.Paths;

/// <summary>Verifies the deterministic four-directional A* pathfinder.</summary>
public sealed class PathfinderTests
{
    /// <summary>A start that already equals the goal is a successful empty path.</summary>
    [Fact]
    public void Start_equal_to_goal_returns_an_empty_path()
    {
        var collision = CreateCollision(new TileRect(0, 0, 4, 4));
        var tile = new TilePosition(2, 2);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, tile, tile);

        Assert.True(result.Success);
        Assert.Equal(PathFailureReason.None, result.Reason);
        Assert.Empty(result.Steps);
    }

    /// <summary>A straight corridor produces one step per tile.</summary>
    [Fact]
    public void Straight_line_is_a_cardinal_run()
    {
        var collision = CreateCollision(new TileRect(0, 0, 8, 8));
        var start = new TilePosition(1, 1);
        var goal = new TilePosition(4, 1);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);

        Assert.True(result.Success);
        Assert.Equal(3, result.Steps.Length);
        Assert.All(result.Steps, step => Assert.Equal(Direction.Right, step));
        AssertLegal(collision, result, start, goal);
    }

    /// <summary>An L-shaped route is the shortest combined horizontal and vertical run.</summary>
    [Fact]
    public void L_shaped_route_is_shortest()
    {
        var collision = CreateCollision(new TileRect(0, 0, 8, 8));
        var start = new TilePosition(0, 0);
        var goal = new TilePosition(2, 3);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);

        Assert.True(result.Success);
        Assert.Equal(
            [Direction.Right, Direction.Right, Direction.Down, Direction.Down, Direction.Down],
            result.Steps.ToArray());
        AssertLegal(collision, result, start, goal);
    }

    /// <summary>A one-tile-wide corridor is traversable end to end.</summary>
    [Fact]
    public void Corridor_is_traversable()
    {
        var obstacles = new HashSet<TilePosition>();
        for (var x = 0; x < 8; x++)
        {
            obstacles.Add(new TilePosition(x, 0));
            obstacles.Add(new TilePosition(x, 2));
        }

        var collision = CreateCollision(new TileRect(0, 0, 8, 3), obstacles);
        var start = new TilePosition(0, 1);
        var goal = new TilePosition(7, 1);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);

        Assert.True(result.Success);
        Assert.Equal(7, result.Steps.Length);
        AssertLegal(collision, result, start, goal);
    }

    /// <summary>A wall with a single gap forces a detour a greedy step would not find.</summary>
    [Fact]
    public void A_gap_in_a_wall_forces_a_detour()
    {
        var obstacles = new HashSet<TilePosition>();
        for (var y = 0; y <= 3; y++)
        {
            obstacles.Add(new TilePosition(2, y));
        }

        var collision = CreateCollision(new TileRect(0, 0, 5, 5), obstacles);
        var start = new TilePosition(1, 2);
        var goal = new TilePosition(3, 2);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);

        Assert.True(result.Success);
        Assert.Equal(6, result.Steps.Length);
        Assert.Contains(new TilePosition(2, 4), Tiles(start, result.Steps));
        AssertLegal(collision, result, start, goal);
    }

    /// <summary>A tile enclosed by walls is unreachable.</summary>
    [Fact]
    public void An_enclosed_goal_is_unreachable()
    {
        var collision = CreateCollision(
            new TileRect(0, 0, 5, 5),
            [new TilePosition(3, 4), new TilePosition(4, 3)]);
        var start = new TilePosition(0, 0);
        var goal = new TilePosition(4, 4);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);

        Assert.False(result.Success);
        Assert.Equal(PathFailureReason.Unreachable, result.Reason);
        Assert.Empty(result.Steps);
    }

    /// <summary>An enclosed start cannot reach anything.</summary>
    [Fact]
    public void An_enclosed_start_is_unreachable()
    {
        var collision = CreateCollision(
            new TileRect(0, 0, 5, 5),
            [new TilePosition(1, 0), new TilePosition(0, 1)]);
        var start = new TilePosition(0, 0);
        var goal = new TilePosition(4, 4);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);

        Assert.False(result.Success);
        Assert.Equal(PathFailureReason.Unreachable, result.Reason);
    }

    /// <summary>Equal-cost routes always resolve to the same tile-index tie-break.</summary>
    [Fact]
    public void Equal_cost_routes_choose_the_same_tie_break()
    {
        var collision = CreateCollision(new TileRect(0, 0, 3, 3));
        var start = new TilePosition(0, 0);
        var goal = new TilePosition(2, 2);
        Direction[]? first = null;

        for (var attempt = 0; attempt < 64; attempt++)
        {
            var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);

            Assert.True(result.Success);
            Assert.Equal(4, result.Steps.Length);
            AssertLegal(collision, result, start, goal);

            var steps = result.Steps.ToArray();
            first ??= steps;
            Assert.Equal(first, steps);
        }

        Assert.Equal(
            [Direction.Right, Direction.Right, Direction.Down, Direction.Down],
            first);
    }

    /// <summary>Negative tile coordinates are handled without special cases.</summary>
    [Fact]
    public void Negative_tile_coordinates_are_supported()
    {
        var collision = CreateCollision(new TileRect(-8, -8, 9, 9));
        var start = new TilePosition(-6, -5);
        var goal = new TilePosition(-2, -2);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);

        Assert.True(result.Success);
        Assert.Equal(7, result.Steps.Length);
        AssertLegal(collision, result, start, goal);
    }

    /// <summary>An out-of-bounds endpoint fails before any search work.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Out_of_bounds_endpoints_are_rejected(bool startOutside)
    {
        var collision = CreateCollision(new TileRect(0, 0, 4, 4));
        var inside = new TilePosition(1, 1);
        var outside = new TilePosition(-1, 1);
        var start = startOutside ? outside : inside;
        var goal = startOutside ? inside : outside;

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);

        Assert.False(result.Success);
        Assert.Equal(PathFailureReason.OutOfBounds, result.Reason);
        Assert.Empty(result.Steps);
    }

    /// <summary>A blocked start or goal is reported distinctly and yields no path.</summary>
    [Fact]
    public void Blocked_endpoints_are_reported()
    {
        var blockedStart = new TilePosition(0, 0);
        var blockedGoal = new TilePosition(3, 3);
        var collision = CreateCollision(
            new TileRect(0, 0, 4, 4),
            [blockedStart, blockedGoal]);

        var startBlocked = Pathfinder.FindPath(
            collision,
            TestMapCatalog.MapId,
            blockedStart,
            new TilePosition(2, 2));

        Assert.False(startBlocked.Success);
        Assert.Equal(PathFailureReason.StartBlocked, startBlocked.Reason);
        Assert.Empty(startBlocked.Steps);

        var goalBlocked = Pathfinder.FindPath(
            collision,
            TestMapCatalog.MapId,
            new TilePosition(2, 2),
            blockedGoal);

        Assert.False(goalBlocked.Success);
        Assert.Equal(PathFailureReason.GoalBlocked, goalBlocked.Reason);
        Assert.Empty(goalBlocked.Steps);
    }

    /// <summary>The node bound stops a search that would otherwise explore the whole map.</summary>
    [Fact]
    public void Node_limit_stops_an_exhaustive_search()
    {
        var collision = CreateCollision(new TileRect(0, 0, 32, 32));
        var start = new TilePosition(0, 0);
        var goal = new TilePosition(31, 31);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal, maxNodes: 8);

        Assert.False(result.Success);
        Assert.Equal(PathFailureReason.NodeLimit, result.Reason);
        Assert.Empty(result.Steps);
    }

    /// <summary>Dynamic occupancy is avoided, and an occupied goal is rejected.</summary>
    [Fact]
    public void Dynamic_occupancy_is_respected()
    {
        var map = TestMapCatalog.Create(new TileRect(0, 0, 4, 4));
        var blockedTile = new TilePosition(1, 1);
        var collision = new MapCatalogCollision(
            map,
            (mapId, tile, _) => mapId == TestMapCatalog.MapId && tile == blockedTile);

        var result = Pathfinder.FindPath(
            collision,
            TestMapCatalog.MapId,
            new TilePosition(0, 0),
            new TilePosition(2, 2));

        Assert.True(result.Success);
        Assert.DoesNotContain(blockedTile, Tiles(new TilePosition(0, 0), result.Steps));

        var goalBlocked = Pathfinder.FindPath(
            collision,
            TestMapCatalog.MapId,
            new TilePosition(0, 0),
            blockedTile);

        Assert.False(goalBlocked.Success);
        Assert.Equal(PathFailureReason.GoalBlocked, goalBlocked.Reason);
    }

    /// <summary>The pathing entity can ignore its own occupancy on the start tile.</summary>
    [Fact]
    public void The_ignore_handle_ignores_the_actors_own_occupancy()
    {
        var actor = new EntityHandle(5, 2);
        var start = new TilePosition(0, 0);
        var map = TestMapCatalog.Create(new TileRect(0, 0, 4, 4));
        var collision = new MapCatalogCollision(
            map,
            (mapId, tile, ignore) => mapId == TestMapCatalog.MapId && tile == start && ignore != actor);

        var withoutIgnore = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, new TilePosition(2, 2));
        var withIgnore = Pathfinder.FindPath(
            collision,
            TestMapCatalog.MapId,
            start,
            new TilePosition(2, 2),
            actor);

        Assert.False(withoutIgnore.Success);
        Assert.Equal(PathFailureReason.StartBlocked, withoutIgnore.Reason);
        Assert.True(withIgnore.Success);
        AssertLegal(collision, withIgnore, start, new TilePosition(2, 2));
    }

    /// <summary>A successful result packs into PathFollow and unpacks in traversal order.</summary>
    [Fact]
    public void Successful_steps_pack_into_path_follow()
    {
        var collision = CreateCollision(new TileRect(0, 0, 8, 8));
        var start = new TilePosition(0, 0);
        var goal = new TilePosition(4, 0);

        var result = Pathfinder.FindPath(collision, TestMapCatalog.MapId, start, goal);
        var packed = PathFollow.Empty.WithPath(result.Steps.ToArray());

        Assert.Equal(result.Steps.Length, (int)packed.Length);
        Assert.Equal(result.Steps.Length, packed.Remaining);
        Assert.False(packed.IsComplete);

        for (var step = 0; step < result.Steps.Length; step++)
        {
            Assert.Equal(result.Steps[step], packed.GetStep(step));
        }

        var cursor = packed;
        for (var step = 0; step < result.Steps.Length; step++)
        {
            Assert.Equal(result.Steps[step], cursor.GetStep(cursor.Index));
            cursor = cursor.Advance();
        }

        Assert.True(cursor.IsComplete);
    }

    /// <summary>The node bound must be positive.</summary>
    [Fact]
    public void Max_nodes_must_be_positive()
    {
        var collision = CreateCollision(new TileRect(0, 0, 4, 4));

        Assert.Throws<ArgumentOutOfRangeException>(() => Pathfinder.FindPath(
            collision,
            TestMapCatalog.MapId,
            new TilePosition(0, 0),
            new TilePosition(1, 1),
            maxNodes: 0));
    }

    /// <summary>Builds a published map with an optional blocked set.</summary>
    /// <param name="bounds">The map bounds.</param>
    /// <param name="obstacles">The blocked tiles.</param>
    /// <returns>A collision view over the map.</returns>
    private static MapCatalogCollision CreateCollision(
        TileRect bounds,
        IEnumerable<TilePosition>? obstacles = null)
    {
        var blocked = new HashSet<TilePosition>(obstacles ?? []);
        return new MapCatalogCollision(TestMapCatalog.Create(bounds, blocked.Contains));
    }

    /// <summary>Walks the steps and replays the tiles they visit, including the start.</summary>
    /// <param name="start">The start tile.</param>
    /// <param name="steps">The steps to replay.</param>
    /// <returns>The visited tiles in order.</returns>
    private static List<TilePosition> Tiles(TilePosition start, IEnumerable<Direction> steps)
    {
        var tiles = new List<TilePosition> { start };
        var cursor = start;

        foreach (var step in steps)
        {
            cursor += step.Delta();
            tiles.Add(cursor);
        }

        return tiles;
    }

    /// <summary>Asserts the path is cardinal, walkable, in bounds, and ends on the goal.</summary>
    /// <param name="collision">The collision view.</param>
    /// <param name="result">The result to validate.</param>
    /// <param name="start">The start tile.</param>
    /// <param name="goal">The goal tile.</param>
    private static void AssertLegal(
        MapCatalogCollision collision,
        PathResult result,
        TilePosition start,
        TilePosition goal)
    {
        Assert.True(result.Success);
        Assert.Equal(PathFailureReason.None, result.Reason);

        var cursor = start;
        foreach (var step in result.Steps)
        {
            Assert.True(step.IsCardinal(), $"step {step} is not cardinal");
            cursor += step.Delta();
            Assert.True(collision.IsInBounds(TestMapCatalog.MapId, cursor));
            Assert.False(collision.IsBlocked(TestMapCatalog.MapId, cursor));
        }

        Assert.Equal(goal, cursor);
    }
}
