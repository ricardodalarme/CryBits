using System.Diagnostics;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Free;

namespace CryBits.Mcp;

/// <summary>
/// Walks a player the way a person does: one movement input per tick, around walls. This is the only place
/// that knows how movement is sent.
/// </summary>
public static class Walking
{
    /// <summary>How close counts as standing on a spot, in world units.</summary>
    public const int OnSpot = 200;

    /// <summary>How close counts as next to a character, in world units.</summary>
    public const int Beside = 1100;

    private static readonly (int X, int Y)[] Steps = [(0, -1), (1, 0), (0, 1), (-1, 0)];

    /// <summary>The name of the map the player stands on.</summary>
    public static string MapName(ContentSnapshot content, MapId map) =>
        content.Maps.TryGet(map, out var found) ? content.Localization.Get(found.Definition.Name) : "unknown";

    /// <summary>Walks until the player is within <paramref name="reach"/> world units of the goal.</summary>
    /// <returns>A line saying how it ended.</returns>
    public static async Task<string> ToAsync(
        PlaySession game,
        Player player,
        Func<WorldPosition> goal,
        int reach,
        bool run,
        double seconds,
        CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        var still = Stopwatch.StartNew();
        WorldPosition last = default;
        MapId? started = null;
        try
        {
            while (true)
            {
                var (here, target, map, occupied) = game.With(() =>
                {
                    ReplicaEntity self = player.Self ?? throw new InvalidOperationException($"{player.Name} is not in the world.");
                    HashSet<TilePosition> others = player.World.Entities
                        .Where(entity => entity.Kind != EntityKind.GroundItem && entity.Key != self.Key)
                        .Select(static entity => entity.Position.World.ToTile())
                        .ToHashSet();
                    return (self.Position.World, goal(), player.World.CurrentMap, others);
                });
                started ??= map;
                if (map != started)
                {
                    return "arrived on " + MapName(game.Snapshot, map);
                }

                long x = target.X - here.X;
                long y = target.Y - here.Y;
                if ((x * x) + (y * y) <= (long)reach * reach)
                {
                    return "arrived";
                }

                if (Math.Abs(here.X - last.X) + Math.Abs(here.Y - last.Y) > 100)
                {
                    last = here;
                    still.Restart();
                }

                TilePosition tile = here.ToTile();
                string where = string.Create(CultureInfo.InvariantCulture, $"({tile.X},{tile.Y}) on the way to ({target.ToTile().X},{target.ToTile().Y})");
                if (still.Elapsed.TotalSeconds > 3)
                {
                    return $"stuck at {where}";
                }

                if (waited.Elapsed.TotalSeconds > seconds)
                {
                    return $"gave up after {seconds}s at {where}";
                }

                TilePosition goalTile = target.ToTile();
                WorldPosition aim = target;
                if (tile != goalTile)
                {
                    if (NextStep(game.Snapshot, map, occupied, tile, goalTile) is not { } next)
                    {
                        return $"no path from {where}";
                    }

                    aim = next == goalTile ? target : next.ToWorldCenter();
                }

                var heading = Heading.FromVector(aim.X - here.X, aim.Y - here.Y);
                await game.SendAsync(() => player.Session.SendMoveAsync(heading, run, cancellationToken)).ConfigureAwait(false);
                await Task.Delay(33, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            // The server keeps walking until told to stand.
            if (game.With(() => player.Self is not null))
            {
                await game.SendAsync(() => player.Session.SendMoveAsync(Heading.None, run: false, CancellationToken.None)).ConfigureAwait(false);
                await Task.Delay(150, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static TilePosition? NextStep(ContentSnapshot content, MapId map, HashSet<TilePosition> occupied, TilePosition from, TilePosition goal)
    {
        var collision = new MapCatalogCollision(content.Maps);
        var seen = new HashSet<TilePosition> { from };
        var queue = new Queue<(TilePosition Tile, TilePosition? First)>();
        queue.Enqueue((from, null));
        while (queue.Count > 0 && seen.Count < 20_000)
        {
            (TilePosition tile, TilePosition? first) = queue.Dequeue();
            if (tile == goal)
            {
                return first;
            }

            foreach ((int x, int y) in Steps)
            {
                var next = new TilePosition(tile.X + x, tile.Y + y);
                bool open = next == goal
                    || (collision.IsInBounds(map, next) && !collision.IsBlocked(map, next) && !occupied.Contains(next));
                if (open && seen.Add(next))
                {
                    queue.Enqueue((next, first ?? next));
                }
            }
        }

        return null;
    }
}
