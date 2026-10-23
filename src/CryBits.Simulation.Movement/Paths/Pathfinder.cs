using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Movement.Collision;
using System.Collections.Immutable;

namespace CryBits.Simulation.Movement.Paths;

/// <summary>
/// Deterministic four-directional A* over the tiles of one map.
/// </summary>
/// <remarks>
/// <para>
/// The search is a pure function of its inputs. Neighbours are expanded in a fixed cardinal order and
/// the open set is ordered by <c>fScore</c> (the exact integer step cost plus the Manhattan
/// heuristic), then by tile index in row-major order, then by insertion order. No decision depends on
/// hash iteration, object identity, or wall-clock time, so two hosts reach the same path.
/// </para>
/// <para>
/// A step costs exactly one, so the Manhattan heuristic is admissible and consistent. The returned
/// path is always the shortest one under the deterministic tie-break; the search never returns a
/// partial path and validates the reconstructed route before reporting success.
/// </para>
/// <para>
/// Static and dynamic blocking both come from <see cref="IMapCollision"/>. The overload that accepts
/// an <see cref="EntityHandle"/> lets the pathing entity ignore its own occupancy, which is what a
/// zone will do for an NPC that already stands on its start tile.
/// </para>
/// </remarks>
public static class Pathfinder
{
    /// <summary>The default upper bound on discovered tiles.</summary>
    public const int DefaultMaxNodes = 4096;

    private static readonly Direction[] NeighbourDirections =
    [
        Direction.Up,
        Direction.Right,
        Direction.Down,
        Direction.Left,
    ];

    /// <summary>Finds a shortest cardinal path between two tiles.</summary>
    /// <param name="map">The collision view to query.</param>
    /// <param name="mapId">The map the search runs on.</param>
    /// <param name="start">The tile the actor occupies.</param>
    /// <param name="goal">The tile the actor wants to reach.</param>
    /// <param name="maxNodes">
    /// The maximum number of distinct tiles the search may discover, including the start. Must be
    /// positive.
    /// </param>
    /// <returns>
    /// A successful path in traversal order, an empty successful path when the start already equals
    /// the goal, or a failure reason. No partial path is ever returned.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxNodes"/> is not positive.</exception>
    public static PathResult FindPath(
        IMapCollision map,
        MapId mapId,
        TilePosition start,
        TilePosition goal,
        int maxNodes = DefaultMaxNodes) =>
        FindPath(map, mapId, start, goal, EntityHandle.None, maxNodes);

    /// <summary>Finds a shortest cardinal path that ignores one entity's occupancy.</summary>
    /// <param name="map">The collision view to query.</param>
    /// <param name="mapId">The map the search runs on.</param>
    /// <param name="start">The tile the actor occupies.</param>
    /// <param name="goal">The tile the actor wants to reach.</param>
    /// <param name="ignore">
    /// The entity that does not count as occupancy, normally the pathing actor.
    /// <see cref="EntityHandle.None"/> ignores nothing.
    /// </param>
    /// <param name="maxNodes">
    /// The maximum number of distinct tiles the search may discover, including the start. Must be
    /// positive.
    /// </param>
    /// <returns>
    /// A successful path in traversal order, an empty successful path when the start already equals
    /// the goal, or a failure reason. No partial path is ever returned.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxNodes"/> is not positive.</exception>
    public static PathResult FindPath(
        IMapCollision map,
        MapId mapId,
        TilePosition start,
        TilePosition goal,
        EntityHandle ignore,
        int maxNodes = DefaultMaxNodes)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxNodes);

        if (!map.IsInBounds(mapId, start) || !map.IsInBounds(mapId, goal))
        {
            return PathResult.Failure(PathFailureReason.OutOfBounds);
        }

        if (map.IsBlocked(mapId, start, ignore))
        {
            return PathResult.Failure(PathFailureReason.StartBlocked);
        }

        if (map.IsBlocked(mapId, goal, ignore))
        {
            return PathResult.Failure(PathFailureReason.GoalBlocked);
        }

        if (start == goal)
        {
            return PathResult.Complete(ImmutableArray<Direction>.Empty);
        }

        var capacity = maxNodes < 256 ? maxNodes : 256;
        var nodes = new List<Node>(capacity);
        var indexes = new Dictionary<TilePosition, int>(capacity);
        var open = new PriorityQueue<int, (long F, long Key, long Order)>();
        var order = 0L;

        nodes.Add(new Node
        {
            Tile = start,
            G = 0,
            F = Manhattan(start, goal),
            Parent = -1,
            FromParent = Direction.None,
            Closed = false,
        });
        indexes.Add(start, 0);
        open.Enqueue(0, (nodes[0].F, TileKey(start), order++));

        while (open.TryDequeue(out var currentIndex, out _))
        {
            var current = nodes[currentIndex];
            if (current.Closed)
            {
                continue;
            }

            current.Closed = true;
            nodes[currentIndex] = current;

            if (current.Tile == goal)
            {
                return Reconstruct(nodes, currentIndex, map, mapId, start, goal, ignore);
            }

            foreach (var direction in NeighbourDirections)
            {
                var delta = direction.Delta();
                var x = (long)current.Tile.X + delta.X;
                var y = (long)current.Tile.Y + delta.Y;

                if (x < int.MinValue || x > int.MaxValue || y < int.MinValue || y > int.MaxValue)
                {
                    continue;
                }

                var neighbour = new TilePosition((int)x, (int)y);
                if (!map.IsInBounds(mapId, neighbour) || map.IsBlocked(mapId, neighbour, ignore))
                {
                    continue;
                }

                var g = current.G + 1;
                if (indexes.TryGetValue(neighbour, out var existingIndex))
                {
                    var existing = nodes[existingIndex];
                    if (g >= existing.G)
                    {
                        continue;
                    }

                    existing.G = g;
                    existing.F = g + Manhattan(neighbour, goal);
                    existing.Parent = currentIndex;
                    existing.FromParent = direction;
                    existing.Closed = false;
                    nodes[existingIndex] = existing;
                    open.Enqueue(existingIndex, (existing.F, TileKey(neighbour), order++));
                    continue;
                }

                if (nodes.Count >= maxNodes)
                {
                    return PathResult.Failure(PathFailureReason.NodeLimit);
                }

                var node = new Node
                {
                    Tile = neighbour,
                    G = g,
                    F = g + Manhattan(neighbour, goal),
                    Parent = currentIndex,
                    FromParent = direction,
                    Closed = false,
                };

                var nodeIndex = nodes.Count;
                nodes.Add(node);
                indexes.Add(neighbour, nodeIndex);
                open.Enqueue(nodeIndex, (node.F, TileKey(neighbour), order++));
            }
        }

        return PathResult.Failure(PathFailureReason.Unreachable);
    }

    /// <summary>Rebuilds and validates the path from a closed goal node.</summary>
    /// <param name="nodes">The search nodes.</param>
    /// <param name="goalIndex">The index of the goal node.</param>
    /// <param name="map">The collision view to validate against.</param>
    /// <param name="mapId">The map the search runs on.</param>
    /// <param name="start">The start tile.</param>
    /// <param name="goal">The goal tile.</param>
    /// <param name="ignore">The entity ignored by the occupancy checks.</param>
    /// <returns>The validated path, or <see cref="PathFailureReason.Unreachable"/> if it is illegal.</returns>
    private static PathResult Reconstruct(
        List<Node> nodes,
        int goalIndex,
        IMapCollision map,
        MapId mapId,
        TilePosition start,
        TilePosition goal,
        EntityHandle ignore)
    {
        var length = nodes[goalIndex].G;
        var steps = new List<Direction>(length < int.MaxValue ? (int)length : 0);

        for (var cursor = goalIndex; nodes[cursor].Parent >= 0; cursor = nodes[cursor].Parent)
        {
            steps.Add(nodes[cursor].FromParent);
        }

        steps.Reverse();

        var tile = start;
        foreach (var direction in steps)
        {
            if (!direction.IsCardinal())
            {
                return PathResult.Failure(PathFailureReason.Unreachable);
            }

            tile += direction.Delta();

            if (!map.IsInBounds(mapId, tile) || map.IsBlocked(mapId, tile, ignore))
            {
                return PathResult.Failure(PathFailureReason.Unreachable);
            }
        }

        if (tile != goal)
        {
            return PathResult.Failure(PathFailureReason.Unreachable);
        }

        return PathResult.Complete([.. steps]);
    }

    /// <summary>Computes the admissible Manhattan distance between two tiles.</summary>
    /// <param name="from">The origin tile.</param>
    /// <param name="to">The target tile.</param>
    /// <returns>The sum of the absolute axis distances.</returns>
    private static long Manhattan(TilePosition from, TilePosition to) =>
        Math.Abs((long)from.X - to.X) + Math.Abs((long)from.Y - to.Y);

    /// <summary>
    /// Linearizes a tile for the deterministic tie-break.
    /// </summary>
    /// <remarks>
    /// The key orders rows by ascending Y and tiles inside a row by ascending X, which is the same
    /// order as <c>y * width + x</c> for any grid wide enough to hold the coordinates. It is a total
    /// order independent of map bounds, so the tie-break never needs a width the collision interface
    /// does not expose.
    /// </remarks>
    /// <param name="tile">The tile to linearize.</param>
    /// <returns>A key that sorts by row and then by column.</returns>
    private static long TileKey(TilePosition tile) => ((long)tile.Y << 32) + tile.X;

    /// <summary>One discovered tile of the search graph.</summary>
    private struct Node
    {
        /// <summary>The tile position.</summary>
        public TilePosition Tile;

        /// <summary>The exact cost from the start.</summary>
        public long G;

        /// <summary>The estimated total cost through this node.</summary>
        public long F;

        /// <summary>The index of the parent node, or -1 for the start.</summary>
        public int Parent;

        /// <summary>The direction taken from the parent to this node.</summary>
        public Direction FromParent;

        /// <summary>Whether the node has been expanded.</summary>
        public bool Closed;
    }
}
