using System.Diagnostics;
using System.Globalization;
using CryBits.Client.Commands;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps.Tiles;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Cli.Mcp.Play;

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

    /// <summary>How long to let another character clear a crowded tile before sharing its route, in seconds.</summary>
    public const double OccupiedPauseSeconds = 0.5;

    private static readonly (int X, int Y)[] Steps = [(0, -1), (1, 0), (0, 1), (-1, 0)];

    /// <summary>The name of the map the player stands on.</summary>
    public static string MapName(ContentSnapshot content, MapId map) =>
        content.Maps.TryGet(map, out var found) ? content.Localization.Get(found.Definition.Name) : "unknown";

    /// <summary>Finds the first tile on a shortest route to <paramref name="goal"/>.</summary>
    /// <param name="content">The loaded game content.</param>
    /// <param name="map">The map the route is planned on.</param>
    /// <param name="from">The tile the walker stands on.</param>
    /// <param name="goal">The goal tile.</param>
    /// <param name="occupied">
    /// Tiles that hold other characters or ground items and should be avoided, or <see langword="null"/> to
    /// consider only the static walls of the map.
    /// </param>
    /// <param name="shut">Tiles that map events block for this player, or <see langword="null"/>.</param>
    /// <param name="floor">The floor the walker is on. The goal counts on either floor.</param>
    /// <remarks>
    /// A route stays a tile away from warps it is not going to when it can: steering answers late on a
    /// busy machine, and a body that runs past a corner there leaves the map.
    /// </remarks>
    /// <returns>
    /// The next tile of a shortest route, or <see langword="null"/> when the goal cannot be reached. The goal
    /// tile itself may be occupied: the walker stops next to a character before stepping onto it.
    /// </returns>
    public static TilePosition? NextStep(
        ContentSnapshot content,
        MapId map,
        TilePosition from,
        TilePosition goal,
        IReadOnlySet<TilePosition>? occupied = null,
        IReadOnlySet<TilePosition>? shut = null,
        int floor = Floors.Ground
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        if (from == goal)
        {
            return goal;
        }

        var berth = WarpBerth(content, map, goal);
        berth.UnionWith(occupied ?? (IEnumerable<TilePosition>)[]);
        return Search(content, map, from, floor, goal, berth, shut)
            ?? Search(content, map, from, floor, goal, occupied, shut);
    }

    // The warps that do not lead where the walker is going, each with the tiles around it.
    private static HashSet<TilePosition> WarpBerth(ContentSnapshot content, MapId map, TilePosition goal)
    {
        var tiles = new HashSet<TilePosition>();
        if (!content.Maps.TryGet(map, out var found))
        {
            return tiles;
        }

        foreach (var warp in found.Definition.Warps)
        {
            if (Math.Max(Math.Abs(warp.From.X - goal.X), Math.Abs(warp.From.Y - goal.Y)) <= 1)
            {
                continue;
            }

            for (var y = -1; y <= 1; y++)
            {
                for (var x = -1; x <= 1; x++)
                {
                    tiles.Add(new TilePosition(warp.From.X + x, warp.From.Y + y));
                }
            }
        }

        return tiles;
    }

    private static TilePosition? Search(
        ContentSnapshot content,
        MapId map,
        TilePosition from,
        int floor,
        TilePosition goal,
        IReadOnlySet<TilePosition>? avoided,
        IReadOnlySet<TilePosition>? shut
    )
    {
        var walls = new MapWalls(new MapCatalogCollision(content.Maps), map);
        var seen = new HashSet<(TilePosition, int)> { (from, floor) };
        var queue = new Queue<(TilePosition Tile, int Floor, TilePosition? First)>();
        queue.Enqueue((from, floor, null));
        while (queue.Count > 0 && seen.Count < 20_000)
        {
            (var tile, var level, var first) = queue.Dequeue();
            var standing = walls.FloorsAt(tile);
            var around = new FloorWalls<MapWalls>(walls, level, standing);
            foreach ((var x, var y) in Steps)
            {
                var next = new TilePosition(tile.X + x, tile.Y + y);
                // The goal may be solid, as with someone to walk up to, but stairs stay closed from under a bridge.
                var isGoal =
                    next == goal
                    && (
                        level == Floors.Ground
                            ? standing != FloorTiles.Bridge || (walls.FloorsAt(next) & FloorTiles.Stairs) == 0
                            : walls.FloorsAt(next) != FloorTiles.None
                    );
                var open =
                    isGoal
                    || (
                        walls.Collision.IsInBounds(map, next)
                        && !around.IsSolid(next)
                        && (shut is null || !shut.Contains(next))
                        && (avoided is null || !avoided.Contains(next))
                    );
                var onto = Floors.After(level, standing, walls.FloorsAt(next));
                if (!open || !seen.Add((next, onto)))
                {
                    continue;
                }

                if (next == goal)
                {
                    return first ?? next;
                }

                queue.Enqueue((next, onto, first ?? next));
            }
        }

        return null;
    }

    // The tiles the events this player sees as solid stand on. Call inside With.
    private static HashSet<TilePosition> Shut(PlaySession game, Player player)
    {
        var tiles = new HashSet<TilePosition>();
        if (player.Self is not { } self || !game.Snapshot.Maps.TryGet(self.Events.Map, out var map))
        {
            return tiles;
        }

        foreach (var seen in self.Events.Seen)
        {
            var placement = map.Definition.Events[seen.Placement];
            if (
                !game.Snapshot.Definitions.Events.TryGet(placement.Event, out var definition)
                || seen.Page >= definition.Pages.Length
                || !definition.Pages[seen.Page].Blocks
            )
            {
                continue;
            }

            for (var y = 0; y < placement.Height; y++)
            {
                for (var x = 0; x < placement.Width; x++)
                {
                    tiles.Add(new TilePosition(placement.Position.X + x, placement.Position.Y + y));
                }
            }
        }

        return tiles;
    }

    /// <summary>Turns the player toward a spot, as the talk key needs.</summary>
    /// <param name="game">The running game.</param>
    /// <param name="player">The player to turn.</param>
    /// <param name="goal">The spot to face, read while the game is paused.</param>
    /// <param name="cancellationToken">Cancels the turn.</param>
    public static async Task FaceAsync(
        PlaySession game,
        Player player,
        Func<WorldPosition> goal,
        CancellationToken cancellationToken
    )
    {
        var heading = game.With(() =>
        {
            var from = player.Self!.Position.World;
            var to = goal();
            long x = to.X - from.X;
            long y = to.Y - from.Y;
            return Math.Abs(x) > Math.Abs(y)
                ? (x < 0 ? Heading.Left : Heading.Right)
                : (y < 0 ? Heading.Up : Heading.Down);
        });
        if (game.With(() => player.Self!.Position.Facing == heading.Facing))
        {
            return;
        }

        await game.SendAsync(() =>
                new MovementSender(player.Session.Commands).SendMoveAsync(heading, run: false, cancellationToken)
            )
            .ConfigureAwait(false);
        await PlaySession
            .UntilAsync(() => game.With(() => player.Self!.Position.Facing == heading.Facing), 1, cancellationToken)
            .ConfigureAwait(false);
        await game.SendAsync(() =>
                new MovementSender(player.Session.Commands).SendMoveAsync(Heading.None, run: false, cancellationToken)
            )
            .ConfigureAwait(false);
    }

    /// <summary>Walks until the player is within <paramref name="reach"/> world units of the goal.</summary>
    /// <param name="game">The running game.</param>
    /// <param name="player">The player to walk.</param>
    /// <param name="goal">The current goal position, read while the game is paused.</param>
    /// <param name="reach">How close to the goal counts as arrived, in world units.</param>
    /// <param name="run">Whether to run instead of walk.</param>
    /// <param name="seconds">How long the walk may take.</param>
    /// <param name="cancellationToken">Cancels the walk.</param>
    /// <returns>A line saying how it ended.</returns>
    public static async Task<string> ToAsync(
        PlaySession game,
        Player player,
        Func<WorldPosition> goal,
        int reach,
        bool run,
        double seconds,
        CancellationToken cancellationToken
    )
    {
        var waited = Stopwatch.StartNew();
        var still = Stopwatch.StartNew();
        var occupiedBlocked = new Stopwatch();
        WorldPosition last = default;
        MapId? started = null;
        var deaths = game.With(() => player.Deaths);
        try
        {
            while (true)
            {
                var (here, target, map, occupied, died) = game.With(() =>
                {
                    var self = player.Self
                        ?? throw new InvalidOperationException($"{player.Name} is not in the world.");
                    HashSet<TilePosition> others =
                    [
                        .. player
                            .World.Entities.Where(entity =>
                                entity.Key != self.Key
                                && entity.Kind is EntityKind.Player or EntityKind.Npc
                                && (entity.Vitals.MaxHp <= 0 || entity.Vitals.Hp > 0)
                            )
                            .Select(static entity => entity.Position.World.ToTile()),
                    ];
                    return (self.Position.World, goal(), player.World.CurrentMap, others, player.Deaths != deaths);
                });
                if (died)
                {
                    return "died";
                }

                if (map.IsEmpty)
                {
                    if (waited.Elapsed.TotalSeconds > seconds)
                    {
                        return $"gave up after {seconds}s waiting for the map";
                    }

                    await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                    continue;
                }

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

                var tile = here.ToTile();
                var where = string.Create(
                    CultureInfo.InvariantCulture,
                    $"({tile.X},{tile.Y}) on the way to ({target.ToTile().X},{target.ToTile().Y})"
                );
                if (still.Elapsed.TotalSeconds > 3)
                {
                    return $"stuck at {where}";
                }

                if (waited.Elapsed.TotalSeconds > seconds)
                {
                    return $"gave up after {seconds}s at {where}";
                }

                var goalTile = target.ToTile();
                var aim = target;
                if (tile != goalTile)
                {
                    var shut = game.With(() => Shut(game, player));
                    var floor = game.With(() => player.Self!.Position.Floor);
                    var next = NextStep(game.Snapshot, map, tile, goalTile, occupied, shut, floor);
                    if (next is null)
                    {
                        next = NextStep(game.Snapshot, map, tile, goalTile, shut: shut, floor: floor);
                        if (next is null)
                        {
                            return $"no path from {where}";
                        }

                        // Other characters stand on the only free tiles right now. Give them a moment to
                        // step aside, then share the route instead of treating a moving body as a wall.
                        if (!occupiedBlocked.IsRunning)
                        {
                            occupiedBlocked.Restart();
                        }

                        if (occupiedBlocked.Elapsed.TotalSeconds < OccupiedPauseSeconds)
                        {
                            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                            continue;
                        }
                    }
                    else
                    {
                        occupiedBlocked.Reset();
                    }

                    var step = next.Value;
                    aim = step == goalTile ? target : step.ToWorldCenter();
                }

                var heading = Heading.FromVector(aim.X - here.X, aim.Y - here.Y);
                await game.SendAsync(() =>
                        new MovementSender(player.Session.Commands).SendMoveAsync(heading, run, cancellationToken)
                    )
                    .ConfigureAwait(false);
                await Task.Delay(33, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            // The server keeps walking until told to stand.
            if (game.With(() => player.Self is not null))
            {
                await game.SendAsync(() =>
                        new MovementSender(player.Session.Commands).SendMoveAsync(
                            Heading.None,
                            run: false,
                            CancellationToken.None
                        )
                    )
                    .ConfigureAwait(false);
                await PlaySession
                    .UntilAsync(
                        () => game.With(() => player.Self is not { Movement.Moving: true }),
                        0.5,
                        CancellationToken.None
                    )
                    .ConfigureAwait(false);
            }
        }
    }
}
