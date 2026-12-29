using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Tests.Scenes;

namespace CryBits.Rendering.Tests.Map;

/// <summary>Shared minimap surface, exit clustering, and marker geometry (ADR-062).</summary>
public sealed class MinimapSceneBuilderTests
{
    private static readonly MapId HouseMap = new(Guid.Parse("11111111-1111-4111-8111-111111111111"));
    private static readonly MapId WildsMap = new(Guid.Parse("22222222-2222-4222-8222-222222222222"));

    [Fact]
    public void BuildMapSurface_DrawsMapTilesOrCustomPictureOverride()
    {
        var scenes = new SceneBuilder(new MapSceneBuilder(SceneFixture.Assets), SceneFixture.Assets);
        var tileMap = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));

        var tileFrame = MinimapSceneBuilder.BuildMapSurface(
            scenes,
            tileMap,
            SceneFixture.RevisionA,
            maxDimensionPixels: 256
        );

        Assert.True(tileFrame.Camera.ViewportWidth > 0 && tileFrame.Camera.ViewportHeight > 0);
        Assert.Contains(tileFrame.DrawList.Items.OfType<DrawSprite>(), sprite => sprite.Asset == SceneFixture.Tileset);

        var pictureMap = new MapContent(
            tileMap.Definition with
            {
                Minimap = new MapMinimap(enabled: true, picture: SceneFixture.Item),
            },
            tileMap.Chunks
        );

        var pictureFrame = MinimapSceneBuilder.BuildMapSurface(
            scenes,
            pictureMap,
            SceneFixture.RevisionA,
            maxDimensionPixels: 256
        );

        var single = Assert.Single(pictureFrame.DrawList.Items.OfType<DrawSprite>());
        Assert.Equal(SceneFixture.Item, single.Asset);
    }

    [Fact]
    public void CollectExits_MergesAdjacentWarpTilesLeadingToSameMap_AndKeepsDistinctDestinationsSeparate()
    {
        var baseMap = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));
        var definition = baseMap.Definition with
        {
            Warps =
            [
                new WarpEdge(new TilePosition(9, 21), new WarpTarget(HouseMap, new TilePosition(5, 8), Direction.Up)),
                new WarpEdge(new TilePosition(10, 21), new WarpTarget(HouseMap, new TilePosition(6, 8), Direction.Up)),
                new WarpEdge(
                    new TilePosition(39, 14),
                    new WarpTarget(WildsMap, new TilePosition(2, 14), Direction.Right)
                ),
                new WarpEdge(
                    new TilePosition(39, 15),
                    new WarpTarget(WildsMap, new TilePosition(2, 15), Direction.Right)
                ),
            ],
            Areas =
            [
                new MapArea(
                    1,
                    MapAreaKind.Warp,
                    new WorldRect(4096, 4096, 2048, 2048),
                    "Cave Mouth",
                    null,
                    new WarpTarget(HouseMap, new TilePosition(1, 1), Direction.Down)
                ),
            ],
        };

        var exits = MinimapSceneBuilder.CollectExits(definition);

        Assert.Equal(3, exits.Length);
        Assert.Equal(HouseMap, exits[0].TargetMap);
        Assert.Equal(new WorldPosition((9 * 1024 + 512 + 10 * 1024 + 512) / 2, 21 * 1024 + 512), exits[0].Position);
        Assert.Equal(WildsMap, exits[1].TargetMap);
        Assert.Equal(new WorldPosition(39 * 1024 + 512, (14 * 1024 + 512 + 15 * 1024 + 512) / 2), exits[1].Position);
        Assert.Equal(new WorldPosition(5120, 5120), exits[2].Position);
    }

    [Theory]
    [InlineData(1, 1, 14, 14)]
    [InlineData(20, 1, 20, 14)]
    [InlineData(59, 39, 46, 26)]
    public void The_view_stops_at_the_maps_edges(int x, int y, int focusX, int focusY) =>
        Assert.Equal(
            Tile(focusX, focusY),
            MinimapSceneBuilder.Focus(new TileRect(0, 0, 60, 40), Tile(x, y), 2, round: false)
        );

    [Fact]
    public void A_map_smaller_than_the_view_is_centred() =>
        Assert.Equal(Tile(5, 4), MinimapSceneBuilder.Focus(new TileRect(0, 0, 10, 8), Tile(1, 1), 2, round: false));

    [Fact]
    public void A_round_view_keeps_the_player_inside_the_circle_at_a_corner()
    {
        var player = Tile(0, 0);
        var focus = MinimapSceneBuilder.Focus(new TileRect(0, 0, 60, 40), player, 2, round: true);

        var at = MinimapSceneBuilder.WorldToView(player, focus, 100, 2);

        Assert.InRange(MathF.Sqrt(MathF.Pow(at.X - 50, 2) + MathF.Pow(at.Y - 50, 2)), 44f, 46f);
    }

    private static WorldPosition Tile(int x, int y) => new(x * WorldUnits.PerTile, y * WorldUnits.PerTile);

    [Fact]
    public void AppendMarkers_ClipsExitsOutsideRoundCircle_AndShiftsPlayerTipByFacing()
    {
        var player = new WorldPosition(20 * WorldUnits.PerTile, 20 * WorldUnits.PerTile);
        // Place an exit in the corner of the square viewport so it sits inside the square but outside the circle.
        var halfSpan = MinimapSceneBuilder.VisibleSpanTiles(2) * WorldUnits.PerTile / 2 - (2 * WorldUnits.PerTile);
        MinimapExit[] cornerExit = [new(new WorldPosition(player.X + halfSpan, player.Y + halfSpan), WildsMap)];

        var squareList = new DrawListBuilder();
        MinimapSceneBuilder.AppendMarkers(
            squareList,
            player,
            Direction.Up,
            cornerExit,
            viewPixels: 152,
            zoom: 2,
            round: false
        );

        var roundList = new DrawListBuilder();
        MinimapSceneBuilder.AppendMarkers(
            roundList,
            player,
            Direction.Up,
            cornerExit,
            viewPixels: 152,
            zoom: 2,
            round: true
        );

        Assert.True(squareList.Count > roundList.Count);

        var facingDown = new DrawListBuilder();
        MinimapSceneBuilder.AppendMarkers(
            facingDown,
            player,
            Direction.Down,
            [],
            viewPixels: 152,
            zoom: 2,
            round: false
        );
        var upTip = roundList.Build().Items.OfType<DrawQuad>().Last();
        var downTip = facingDown.Build().Items.OfType<DrawQuad>().Last();
        Assert.True(upTip.Destination.Y < downTip.Destination.Y);
    }

    [Fact]
    public void Every_mark_kind_has_its_own_shape_and_only_those_that_point_the_way_stay_on_the_edge()
    {
        var player = new WorldPosition(20_000, 20_000);
        var shapes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kind in Enum.GetValues<MinimapMarkKind>())
        {
            var here = Quads(new MinimapMark(kind, player), round: false);
            shapes.Add(string.Join(';', here.Select(static quad => quad.Destination.ToString())));

            var far = new MinimapMark(kind, new WorldPosition(player.X + 200_000, player.Y));
            var away = Quads(far, round: false);
            Assert.Equal(far.PointsTheWay, away.Count > 0);
            Assert.All(away, static quad => Assert.InRange(quad.Destination.X + quad.Destination.Width, 0, 152));
        }

        Assert.Equal(Enum.GetValues<MinimapMarkKind>().Length, shapes.Count);

        // The mark's quads alone, without the player's pointer that is always drawn.
        List<DrawQuad> Quads(MinimapMark mark, bool round)
        {
            var alone = new DrawListBuilder();
            MinimapSceneBuilder.AppendMarkers(alone, player, Direction.Up, [], 152, 2, round);
            var marked = new DrawListBuilder();
            MinimapSceneBuilder.AppendMarkers(marked, player, Direction.Up, [], 152, 2, round, marks: [mark]);
            var pointer = alone.Build().Items.OfType<DrawQuad>().ToHashSet();
            return [.. marked.Build().Items.OfType<DrawQuad>().Where(quad => !pointer.Contains(quad))];
        }
    }
}
