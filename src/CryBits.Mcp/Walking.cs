using System.Diagnostics;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using CryBits.Simulation.Movement.Collision;

namespace CryBits.Mcp;

/// <summary>
/// Walks a player the way a person does: one movement command at a time, around walls. This is the only place
/// that knows how movement is sent.
/// </summary>
public static class Walking
{
    // TODO(sim-free-movement): the replica does not say which map the player is on yet, so warps are unseen.
    private static MapContent? Current(ContentSnapshot content)
    {
        ClassDefinition? first = content.Definitions.Classes.Items.FirstOrDefault();
        return first is not null && content.Maps.TryGet(first.StartMap, out MapContent? map) ? map : null;
    }

    /// <summary>The name of the map the player stands on.</summary>
    public static string MapName(ContentSnapshot content) =>
        Current(content) is { } map ? content.Localization.Get(map.Definition.Name) : "unknown";

    /// <summary>Walks until the player is within <paramref name="within"/> tiles of the goal.</summary>
    /// <returns>A line saying how it ended.</returns>
    public static async Task<string> ToAsync(
        PlaySession game,
        Player player,
        Func<TilePosition> goal,
        int within,
        bool run,
        double seconds,
        CancellationToken cancellationToken)
    {
        var waited = Stopwatch.StartNew();
        var still = Stopwatch.StartNew();
        TilePosition last = default;
        while (true)
        {
            (TilePosition here, TilePosition target) = game.With(() => (
                (player.Self ?? throw new InvalidOperationException($"{player.Name} is not in the world.")).Position.Tile,
                goal()));
            if (Math.Max(Math.Abs(here.X - target.X), Math.Abs(here.Y - target.Y)) <= within)
            {
                return "arrived";
            }

            if (here != last)
            {
                last = here;
                still.Restart();
            }

            string where = string.Create(CultureInfo.InvariantCulture, $"({here.X},{here.Y}) on the way to ({target.X},{target.Y})");
            if (still.Elapsed.TotalSeconds > 3)
            {
                return $"stuck at {where}";
            }

            if (waited.Elapsed.TotalSeconds > seconds)
            {
                return $"gave up after {seconds}s at {where}";
            }

            // Characters block tiles, so the path goes around them.
            HashSet<TilePosition> occupied = game.With(() => player.World.Entities
                .Where(entity => entity.Kind != EntityKind.GroundItem && entity.Key != player.Session.LocalPlayer.Key)
                .Select(static entity => entity.Position.Tile)
                .ToHashSet());
            Direction direction = NextStep(Current(game.Snapshot), game.Snapshot, occupied, here, target, within);
            if (direction == Direction.None)
            {
                return $"no path from {where}";
            }

            await game.SendAsync(() => player.Session.SendStepAsync(direction, run, cancellationToken)).ConfigureAwait(false);
            await PlaySession.UntilAsync(() => game.With(() => player.Self?.Position.Tile != here), 0.3, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static Direction NextStep(
        MapContent? map,
        ContentSnapshot content,
        HashSet<TilePosition> occupied,
        TilePosition from,
        TilePosition goal,
        int within)
    {
        (Direction Direction, int X, int Y)[] steps =
            [(Direction.Up, 0, -1), (Direction.Right, 1, 0), (Direction.Down, 0, 1), (Direction.Left, -1, 0)];
        var collision = new MapCatalogCollision(content.Maps);
        var seen = new HashSet<TilePosition> { from };
        var queue = new Queue<(TilePosition Tile, Direction First)>();
        queue.Enqueue((from, Direction.None));
        MapId id = map?.Definition.Id ?? default;
        while (queue.Count > 0 && seen.Count < 20_000)
        {
            (TilePosition tile, Direction first) = queue.Dequeue();
            if (first != Direction.None && Math.Max(Math.Abs(tile.X - goal.X), Math.Abs(tile.Y - goal.Y)) <= within)
            {
                return first;
            }

            foreach ((Direction direction, int x, int y) in steps)
            {
                var next = new TilePosition(tile.X + x, tile.Y + y);
                bool open = map is null || (collision.IsInBounds(id, next) && !collision.IsBlocked(id, next));
                if (((open && !occupied.Contains(next)) || next == goal) && seen.Add(next))
                {
                    queue.Enqueue((next, first == Direction.None ? direction : first));
                }
            }
        }

        return Direction.None;
    }
}
