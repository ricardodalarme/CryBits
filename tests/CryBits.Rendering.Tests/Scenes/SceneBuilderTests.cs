using CryBits.Content.Assets;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Tests.Scenes;

/// <summary>Scene composition: layer order, entity sorting, interpolation, and culling.</summary>
public sealed class SceneBuilderTests
{
    private static readonly CameraView Camera = new(0, 0, 1, 32, 800, 608);

    [Fact]
    public void Build_OrdersGroundEntitiesCharactersFringeAndOverlays()
    {
        var replica = SceneFixture.Replica(
            SceneFixture.Spawn(2, SceneFixture.KeyB, EntityKind.Player, 2, 2, SceneFixture.Character),
            SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.GroundItem, 2, 2, SceneFixture.Item)
        );

        var frame = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
                Replica = replica,
                Overlays = Overlay(),
            }
        );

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
            frame.DrawList.Items.Select(Describe)
        );
    }

    [Fact]
    public void Build_SortsEqualLayerAndYByDurableKey()
    {
        var replica = SceneFixture.Replica(
            SceneFixture.Spawn(7, SceneFixture.KeyB, EntityKind.Player, 3, 3, SceneFixture.Item),
            SceneFixture.Spawn(8, SceneFixture.KeyA, EntityKind.Player, 3, 3, SceneFixture.Character)
        );

        var frame = Build(Request(replica));

        var characters = frame
            .DrawList.Items.OfType<DrawSprite>()
            .Where(sprite => sprite.Layer == SceneLayers.Characters)
            .ToArray();

        Assert.Equal(2, characters.Length);
        Assert.Equal(SceneFixture.Character, characters[0].Asset);
        Assert.Equal(SceneFixture.Item, characters[1].Asset);
    }

    [Fact]
    public void Build_UsesTheInjectedPlacementForInterpolation()
    {
        var replica = SceneFixture.Replica(
            SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.Player, 2, 2, SceneFixture.Character)
        );

        var frame = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
                Replica = replica,
                Placement = _ => new WorldPosition(4096, 5120),
            }
        );

        var character = frame
            .DrawList.Items.OfType<DrawSprite>()
            .Single(sprite => sprite.Asset == SceneFixture.Character);

        Assert.Equal(new RectF(4096, 5120, 1024, 1024), character.Destination);
        Assert.Equal(5120, character.YSort);
    }

    [Fact]
    public void Build_SkipsEntitiesWithoutARenderableSprite()
    {
        var replica = SceneFixture.Replica(
            SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.Player, 2, 2, AssetId.Empty),
            SceneFixture.Spawn(
                2,
                SceneFixture.KeyB,
                EntityKind.Player,
                3,
                3,
                new AssetId(new Guid("00000000-0000-0000-0000-0000000000ff"))
            )
        );

        var frame = Build(Request(replica));

        Assert.DoesNotContain(frame.DrawList.Items.OfType<DrawSprite>(), sprite =>
            sprite.Layer == SceneLayers.Characters
        );
    }

    [Fact]
    public void Build_CullsChunksOutsideTheCamera()
    {
        var frame = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0), new ChunkCoord(5, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
            }
        );

        Assert.Equal(1, frame.VisibleChunkCount);
        Assert.Equal(2, frame.DrawList.Items.OfType<DrawSprite>().Count());
    }

    [Fact]
    public void Build_IncludesEveryChunkWhenCullingIsDisabled()
    {
        var frame = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0), new ChunkCoord(5, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
                CullChunks = false,
            }
        );

        Assert.Equal(2, frame.VisibleChunkCount);
        Assert.Equal(4, frame.DrawList.Items.OfType<DrawSprite>().Count());
    }

    [Fact]
    public void Build_MapOnlyFrameHasNoEntitySprites()
    {
        var frame = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
            }
        );

        Assert.Equal(3, frame.CommandCount);
        Assert.Equal(2, frame.DrawList.Items.OfType<DrawSprite>().Count());
    }

    [Fact]
    public void Build_GroundEntitySortsBeforeCharacterOnTheSameY()
    {
        var replica = SceneFixture.Replica(
            SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.Effect, 2, 2, SceneFixture.Item),
            SceneFixture.Spawn(2, SceneFixture.KeyB, EntityKind.Npc, 2, 2, SceneFixture.Character)
        );

        var frame = Build(Request(replica));

        var entitySprites = frame
            .DrawList.Items.OfType<DrawSprite>()
            .Where(sprite =>
                sprite.Asset is { } asset && (asset == SceneFixture.Item || asset == SceneFixture.Character)
            )
            .ToArray();

        Assert.Equal(SceneLayers.GroundEntities, entitySprites[0].Layer);
        Assert.Equal(SceneLayers.Characters, entitySprites[1].Layer);
    }

    [Fact]
    public void Build_AppendsOverlayStructuralCommandsAfterTheWorldDraws()
    {
        var overlays = new DrawListBuilder();
        var screen = new CameraView(0, 0, 1, 1, 800, 608);
        var clip = new RectI(0, 0, 10, 10);
        overlays.Add(new SetCamera(screen));
        overlays.Add(new SetScissor(clip));
        overlays.Add(new DrawQuad(new RectF(400, 400, 10, 10), Rgba.White, SceneLayers.Overlays, 0));

        var frame = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
                Overlays = overlays.Build(),
            }
        );

        DrawCommand[] items = [.. frame.DrawList.Items];
        Assert.IsType<SetCamera>(items[0]);
        Assert.Equal(Camera, ((SetCamera)items[0]).Camera);
        Assert.Equal(2, items.OfType<SetCamera>().Count());
        Assert.IsType<SetCamera>(items[^3]);
        Assert.Equal(screen, ((SetCamera)items[^3]).Camera);
        Assert.Equal(clip, Assert.IsType<SetScissor>(items[^2]).Rect);
        Assert.Equal(SceneLayers.Overlays, Assert.IsType<DrawQuad>(items[^1]).Layer);
    }

    [Fact]
    public void Build_RejectsAnUninitializedCamera()
    {
        var sceneBuilder = new SceneBuilder(new MapSceneBuilder(SceneFixture.Assets), SceneFixture.Assets);

        Assert.Throws<ArgumentException>(() =>
            sceneBuilder.Build(
                new SceneBuildRequest
                {
                    Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                    Revision = SceneFixture.RevisionA,
                    Camera = default,
                }
            )
        );
    }

    [Fact]
    public void Build_OffsetsEntitySpritesByTheAssetPivot()
    {
        var sprite = new AssetId(new Guid("00000000-0000-0000-0000-0000000000e1"));
        var catalog = new AssetCatalog([
            SceneFixture.Descriptor(SceneFixture.Tileset, 64, 32),
            SceneFixture.Descriptor(SceneFixture.Fringe, 64, 32),
            SceneFixture.Descriptor(sprite, 32, 32, pivotX: 4, pivotY: 8),
        ]);
        var replica = SceneFixture.Replica(SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.Player, 2, 2, sprite));

        var frame = new SceneBuilder(new MapSceneBuilder(catalog), catalog).Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
                Replica = replica,
            }
        );

        var character = frame.DrawList.Items.OfType<DrawSprite>().Single(draw => draw.Asset == sprite);

        Assert.Equal(new RectF(2048 - 128, 2048 - 256, 1024, 1024), character.Destination);
    }

    [Fact]
    public void Build_MergesEqualYSortAcrossChunksInManifestOrder()
    {
        var wideCamera = new CameraView(0, 0, 1, 32, 1600, 608);
        var frame = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0), new ChunkCoord(1, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = wideCamera,
            }
        );

        var ground = frame
            .DrawList.Items.OfType<DrawSprite>()
            .Where(sprite => sprite.Layer == SceneLayers.Ground)
            .ToArray();

        Assert.Equal(2, ground.Length);
        Assert.Equal(0, ground[0].Destination.X);
        Assert.Equal(32 * 1024, ground[1].Destination.X);
        Assert.Equal(0, ground[0].YSort);
        Assert.Equal(0, ground[1].YSort);
    }

    [Fact]
    public void Build_CullsEntitiesAtTheViewportEdges()
    {
        var replica = SceneFixture.Replica(
            SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.Player, 0, 0, SceneFixture.Character)
        );
        var edgeCamera = new CameraView(0, 0, 1, 1, 100, 100);

        var inside = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = edgeCamera,
                Replica = replica,
                Placement = _ => new WorldPosition(68, 0),
            }
        );

        var outside = Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = edgeCamera,
                Replica = replica,
                Placement = _ => new WorldPosition(100, 0),
            }
        );

        Assert.Single(inside.DrawList.Items.OfType<DrawSprite>(), sprite => sprite.Layer == SceneLayers.Characters);
        Assert.DoesNotContain(outside.DrawList.Items.OfType<DrawSprite>(), sprite =>
            sprite.Layer == SceneLayers.Characters
        );
    }

    [Fact]
    public void Build_ReusesTheCachedChunkAcrossFrames()
    {
        var maps = new MapSceneBuilder(SceneFixture.Assets);
        var builder = new SceneBuilder(maps, SceneFixture.Assets);
        var map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));

        builder.Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
            }
        );
        builder.Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
            }
        );

        Assert.Equal(1, maps.Misses);
        Assert.Equal(1, maps.Hits);
    }

    [Fact]
    public void Build_RebuildsChunksAfterAnEdit()
    {
        var maps = new MapSceneBuilder(SceneFixture.Assets);
        var builder = new SceneBuilder(maps, SceneFixture.Assets);
        var map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));
        builder.Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
            }
        );

        maps.Invalidate(SceneFixture.MapId, new ChunkCoord(0, 0));
        builder.Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
            }
        );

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

    private static string Describe(DrawCommand command) =>
        command switch
        {
            SetCamera camera => FormattableString.Invariant(
                $"camera({camera.Camera.OriginX},{camera.Camera.OriginY},{camera.Camera.ZoomNumerator}/{camera.Camera.ZoomDenominator})"
            ),
            DrawSprite sprite => FormattableString.Invariant(
                $"sprite({NameOf(sprite.Asset)},{sprite.Destination.X},{sprite.Destination.Y},{sprite.Destination.Width},{sprite.Destination.Height},{sprite.Layer},{sprite.YSort})"
            ),
            DrawQuad quad => FormattableString.Invariant(
                $"quad({quad.Destination.X},{quad.Destination.Y},{quad.Destination.Width},{quad.Destination.Height},{quad.Layer},{quad.YSort})"
            ),
            _ => command.GetType().Name,
        };

    private static string NameOf(AssetId asset) =>
        asset switch
        {
            var value when value == SceneFixture.Tileset => "tileset",
            var value when value == SceneFixture.Fringe => "fringe",
            var value when value == SceneFixture.Character => "character",
            var value when value == SceneFixture.Item => "item",
            _ => asset.Value.ToString("N"),
        };
}
