using CryBits.Cli.Mcp;
using CryBits.Cli.Services;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Content.Reading;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Cli.Tests;

/// <summary>Route planning used by the walk tool against the real starter game maps.</summary>
public sealed class WalkingTests
{
    [Fact]
    public void Route_from_the_wilds_center_to_the_village_warp_stays_open()
    {
        ContentSnapshot content = StarterContent();
        MapId wilds = NamedMap(content, "Old wilds");
        MapId village = NamedMap(content, "Clearing village");
        var from = new TilePosition(19, 16);
        var goal = new TilePosition(0, 14);

        List<TilePosition>? route = Plan(content, wilds, from, goal, occupied: null);
        Assert.NotNull(route);
        Assert.Equal(goal, route[^1]);

        // The exact failure a stale map caused: this goal is walled off on the village map.
        Assert.Null(Walking.NextStep(content, village, from, goal));
    }

    [Fact]
    public void Route_avoids_occupied_tiles_without_treating_them_as_walls()
    {
        ContentSnapshot content = StarterContent();
        MapId wilds = NamedMap(content, "Old wilds");
        var from = new TilePosition(19, 16);
        var goal = new TilePosition(0, 14);
        var blocker = new TilePosition(19, 15);
        var occupied = new HashSet<TilePosition> { blocker };

        List<TilePosition>? route = Plan(content, wilds, from, goal, occupied);
        Assert.NotNull(route);
        Assert.Equal(goal, route[^1]);
        Assert.DoesNotContain(blocker, route);

        // A route exists through the same corridor when the moving body steps away or the goal is occupied.
        Assert.NotNull(Walking.NextStep(content, wilds, from, goal));
        Assert.NotNull(Walking.NextStep(content, wilds, from, goal, new HashSet<TilePosition> { goal }));
    }

    [Fact]
    public void Route_reports_no_path_when_the_static_map_blocks_the_goal()
    {
        ContentSnapshot content = StarterContent();
        MapId village = NamedMap(content, "Clearing village");
        var from = new TilePosition(19, 16);
        var blockedCorner = new TilePosition(0, 14);

        Assert.Null(Walking.NextStep(content, village, from, blockedCorner));
        Assert.Equal(new TilePosition(19, 16), Walking.NextStep(content, village, from, from));
    }

    [Fact]
    public void Route_keeps_away_from_a_warp_it_is_not_going_to()
    {
        ContentSnapshot content = StarterContent();
        MapId village = NamedMap(content, "Clearing village");

        // From below the door of the house to the road into the wilds, which ends on a warp of its own.
        var goal = new TilePosition(39, 14);
        List<TilePosition>? route = Plan(content, village, new(10, 23), goal, occupied: null);
        List<TilePosition>? into = Plan(content, village, new(10, 23), new(10, 21), occupied: null);

        Assert.NotNull(route);
        Assert.Equal(goal, route[^1]);
        Assert.DoesNotContain(route, tile => tile.X is >= 8 and <= 11 && tile.Y is >= 20 and <= 22);
        Assert.NotNull(into);
    }

    private static List<TilePosition>? Plan(
        ContentSnapshot content,
        MapId map,
        TilePosition from,
        TilePosition goal,
        IReadOnlySet<TilePosition>? occupied)
    {
        var route = new List<TilePosition>();
        TilePosition tile = from;
        for (var step = 0; step < 500; step++)
        {
            if (tile == goal)
            {
                return route;
            }

            TilePosition? next = Walking.NextStep(content, map, tile, goal, occupied);
            if (next is null)
            {
                return null;
            }

            tile = next.Value;
            route.Add(tile);
        }

        return null;
    }

    private static MapId NamedMap(ContentSnapshot content, string name)
    {
        foreach (var map in content.Maps.Items)
        {
            if (content.Localization.Get(map.Definition.Name) == name)
            {
                return map.Definition.Id;
            }
        }

        throw new InvalidOperationException($"The starter game has no map named '{name}'.");
    }

    private static ContentSnapshot StarterContent()
    {
        string sample = SampleRoot();
        string output = Directory.CreateTempSubdirectory("crybits-walking-").FullName;
        try
        {
            var outcome = new ContentBuildService().Build(
                sample,
                ContentBuildService.DefaultAssetRoot(sample),
                output,
                default);
            Assert.True(outcome.Success, string.Join('\n', outcome.Diagnostics.Select(static diagnostic => diagnostic.Message)));
            var read = ContentBundleSnapshotReader.Read(
                File.ReadAllBytes(Path.Combine(output, ContentBuildService.GameBundleFileName)),
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current));
            Assert.NotNull(read.Snapshot);
            return read.Snapshot!;
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    private static string SampleRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "samples", "StarterGame");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("samples/StarterGame was not found above the test output.");
    }
}
