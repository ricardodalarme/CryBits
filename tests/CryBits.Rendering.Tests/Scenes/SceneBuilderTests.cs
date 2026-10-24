using CryBits.Content.Assets;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;

namespace CryBits.Rendering.Tests.Scenes;

/// <summary>Scene composition: layer order, entity sorting, interpolation, and culling.</summary>
public sealed class SceneBuilderTests
{
    private static readonly CameraView Camera = new(0, 0, 1, 32, 800, 608);

    [Fact]
    public void Build_OrdersGroundEntitiesCharactersFringeAndOverlays()
    {
        ReplicaWorld replica = SceneFixture.Replica(
            SceneFixture.Spawn(2, SceneFixture.KeyB, EntityKind.Player, 2, 2, SceneFixture.Character),
            SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.GroundItem, 2, 2, SceneFixture.Item));

        SceneFrame frame = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
                Replica = replica,
                Overlays = Overlay(),
            });

        Assert.Equal(
            new[]
            {
                "camera(0,0,1/32)",
                "sprite(tileset,0,0,1024,1024,0,0)",
                "sprite(item,2048,2048,512,512,100,2048)",
                "sprite(character,2048,2048,1024,1024,200,2048)",
                "sprite(fringe,1024,1024,1024,1024,300,1024)",
                "quad(400,400,10,10,400,0)",
            },
            frame.DrawList.Items.Select(Describe));
    }

    [Fact]
    public void Build_SortsEqualLayerAndYByDurableKey()
    {
        ReplicaWorld replica = SceneFixture.Replica(
            SceneFixture.Spawn(7, SceneFixture.KeyB, EntityKind.Player, 3, 3, SceneFixture.Item),
            SceneFixture.Spawn(8, SceneFixture.KeyA, EntityKind.Player, 3, 3, SceneFixture.Character));

        SceneFrame frame = Build(Request(replica));

        DrawSprite[] characters = frame.DrawList.Items
            .OfType<DrawSprite>()
            .Where(sprite => sprite.Layer == SceneLayers.Characters)
            .ToArray();

        Assert.Equal(2, characters.Length);
        Assert.Equal(SceneFixture.Character, characters[0].Asset);
        Assert.Equal(SceneFixture.Item, characters[1].Asset);
    }

    [Fact]
    public void Build_UsesTheInjectedPlacementForInterpolation()
    {
        ReplicaWorld replica = SceneFixture.Replica(
            SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.Player, 2, 2, SceneFixture.Character));

        SceneFrame frame = Build(new SceneBuildRequest
        {
            Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
            Revision = SceneFixture.RevisionA,
            Camera = Camera,
            Replica = replica,
            Placement = _ => new WorldPosition(4096, 5120),
        });

        DrawSprite character = frame.DrawList.Items
            .OfType<DrawSprite>()
            .Single(sprite => sprite.Asset == SceneFixture.Character);

        Assert.Equal(new RectF(4096, 5120, 1024, 1024), character.Destination);
        Assert.Equal(5120, character.YSort);
    }

    [Fact]
    public void Build_SkipsEntitiesWithoutARenderableSprite()
    {
        ReplicaWorld replica = SceneFixture.Replica(
            SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.Player, 2, 2, AssetId.Empty),
            SceneFixture.Spawn(2, SceneFixture.KeyB, EntityKind.Player, 3, 3, new AssetId(new Guid("00000000-0000-0000-0000-0000000000ff"))));

        SceneFrame frame = Build(Request(replica));

        Assert.DoesNotContain(frame.DrawList.Items.OfType<DrawSprite>(), sprite => sprite.Layer == SceneLayers.Characters);
    }

    [Fact]
    public void Build_CullsChunksOutsideTheCamera()
    {
        SceneFrame frame = Build(new SceneBuildRequest
        {
            Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0), new ChunkCoord(5, 0)),
            Revision = SceneFixture.RevisionA,
            Camera = Camera,
        });

        Assert.Equal(1, frame.VisibleChunkCount);
        Assert.Equal(2, frame.DrawList.Items.OfType<DrawSprite>().Count());
    }

    [Fact]
    public void Build_IncludesEveryChunkWhenCullingIsDisabled()
    {
        SceneFrame frame = Build(new SceneBuildRequest
        {
            Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0), new ChunkCoord(5, 0)),
            Revision = SceneFixture.RevisionA,
            Camera = Camera,
            CullChunks = false,
        });

        Assert.Equal(2, frame.VisibleChunkCount);
        Assert.Equal(4, frame.DrawList.Items.OfType<DrawSprite>().Count());
    }

    [Fact]
    public void Build_MapOnlyFrameHasNoEntitySprites()
    {
        SceneFrame frame = Build(new SceneBuildRequest
        {
            Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
            Revision = SceneFixture.RevisionA,
            Camera = Camera,
        });

        Assert.Equal(3, frame.CommandCount);
        Assert.Equal(2, frame.DrawList.Items.OfType<DrawSprite>().Count());
    }

    [Fact]
    public void Build_GroundEntitySortsBeforeCharacterOnTheSameY()
    {
        ReplicaWorld replica = SceneFixture.Replica(
            SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.Effect, 2, 2, SceneFixture.Item),
            SceneFixture.Spawn(2, SceneFixture.KeyB, EntityKind.Npc, 2, 2, SceneFixture.Character));

        SceneFrame frame = Build(Request(replica));

        DrawSprite[] entitySprites = frame.DrawList.Items
            .OfType<DrawSprite>()
            .Where(sprite => sprite.Asset is { } asset && (asset == SceneFixture.Item || asset == SceneFixture.Character))
            .ToArray();

        Assert.Equal(SceneLayers.GroundEntities, entitySprites[0].Layer);
        Assert.Equal(SceneLayers.Characters, entitySprites[1].Layer);
    }

    [Fact]
    public void Build_ReusesTheCachedChunkAcrossFrames()
    {
        var maps = new MapSceneBuilder(SceneFixture.Assets);
        var builder = new SceneBuilder(maps, SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));

        builder.Build(new SceneBuildRequest { Map = map, Revision = SceneFixture.RevisionA, Camera = Camera });
        builder.Build(new SceneBuildRequest { Map = map, Revision = SceneFixture.RevisionA, Camera = Camera });

        Assert.Equal(1, maps.Misses);
        Assert.Equal(1, maps.Hits);
    }

    [Fact]
    public void Build_RebuildsChunksAfterAnEdit()
    {
        var maps = new MapSceneBuilder(SceneFixture.Assets);
        var builder = new SceneBuilder(maps, SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));
        builder.Build(new SceneBuildRequest { Map = map, Revision = SceneFixture.RevisionA, Camera = Camera });

        maps.Invalidate(SceneFixture.MapId, new ChunkCoord(0, 0));
        builder.Build(new SceneBuildRequest { Map = map, Revision = SceneFixture.RevisionA, Camera = Camera });

        Assert.Equal(2, maps.Misses);
    }

    private static SceneFrame Build(SceneBuildRequest request) =>
        new SceneBuilder(new MapSceneBuilder(SceneFixture.Assets), SceneFixture.Assets).Build(request);

    private static SceneBuildRequest Request(ReplicaWorld replica) =>
        new()
        {
            Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
            Revision = SceneFixture.RevisionA,
            Camera = Camera,
            Replica = replica,
        };

    private static DrawList Overlay()
    {
        var builder = new DrawListBuilder();
        builder.Add(new DrawQuad(new RectF(400, 400, 10, 10), Rgba.White, SceneLayers.Overlays, 0));
        return builder.Build();
    }

    private static string Describe(DrawCommand command) => command switch
    {
        SetCamera camera => FormattableString.Invariant(
            $"camera({camera.Camera.OriginX},{camera.Camera.OriginY},{camera.Camera.ZoomNumerator}/{camera.Camera.ZoomDenominator})"),
        DrawSprite sprite => FormattableString.Invariant(
            $"sprite({NameOf(sprite.Asset)},{sprite.Destination.X},{sprite.Destination.Y},{sprite.Destination.Width},{sprite.Destination.Height},{sprite.Layer},{sprite.YSort})"),
        DrawQuad quad => FormattableString.Invariant(
            $"quad({quad.Destination.X},{quad.Destination.Y},{quad.Destination.Width},{quad.Destination.Height},{quad.Layer},{quad.YSort})"),
        _ => command.GetType().Name,
    };

    private static string NameOf(AssetId asset) => asset switch
    {
        var value when value == SceneFixture.Tileset => "tileset",
        var value when value == SceneFixture.Fringe => "fringe",
        var value when value == SceneFixture.Character => "character",
        var value when value == SceneFixture.Item => "item",
        _ => asset.Value.ToString("N"),
    };
}
