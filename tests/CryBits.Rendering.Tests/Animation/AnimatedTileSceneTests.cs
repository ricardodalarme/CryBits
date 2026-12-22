using CryBits.Content.Assets;
using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Tests.Scenes;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Tests.Animation;

/// <summary>Animated tiles are resolved from the scene's shared clock.</summary>
public sealed class AnimatedTileSceneTests
{
    private static readonly AssetId TileAsset = new(new Guid("00000000-0000-0000-0000-0000000000f1"));

    /// <summary>A flagged animated tile draws the frame for the request tick through the scene draw list.</summary>
    [Fact]
    public void Scene_builder_plays_animated_tiles_with_the_request_tick()
    {
        var descriptor = new AssetDescriptor(
            TileAsset,
            AssetKind.Animation,
            ContentHash.FromUtf8("animated-tile"),
            32,
            16,
            0,
            0,
            0,
            [
                new AnimationFrame(0, 0, 16, 16, 4),
                new AnimationFrame(16, 0, 16, 16, 6),
            ]);
        var assets = new AssetCatalog([descriptor]);
        var map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));
        var coord = new ChunkCoord(0, 0);
        var layer = SceneFixture.Layer((0, 1, 0, 0, TileFlags.Animated));
        var edited = new MapContent(
            map.Definition with { AssetPalette = [AssetId.Empty, TileAsset] },
            map.Chunks.SetItem(coord, SceneFixture.Chunk(coord, layer, TileLayer.Empty)));
        var builder = new SceneBuilder(new MapSceneBuilder(assets), assets);

        DrawSprite first = AnimatedDraw(builder, edited, assets, tick: 0);
        DrawSprite middle = AnimatedDraw(builder, edited, assets, tick: 3);
        DrawSprite next = AnimatedDraw(builder, edited, assets, tick: 4);
        DrawSprite back = AnimatedDraw(builder, edited, assets, tick: 10);

        Assert.Equal(new RectF(0, 0, 16, 16), first.Source);
        Assert.Equal(new RectF(0, 0, 16, 16), middle.Source);
        Assert.Equal(new RectF(16, 0, 16, 16), next.Source);
        Assert.Equal(new RectF(0, 0, 16, 16), back.Source);
    }

    /// <summary>The cached chunk keeps the full static list for non-animated renderers.</summary>
    [Fact]
    public void Map_cached_lists_keep_base_frame_and_expose_templates()
    {
        var descriptor = new AssetDescriptor(
            TileAsset,
            AssetKind.Animation,
            ContentHash.FromUtf8("animated-tile"),
            32,
            16,
            0,
            0,
            0,
            [
                new AnimationFrame(0, 0, 16, 16, 4),
                new AnimationFrame(16, 0, 16, 16, 6),
            ]);
        var assets = new AssetCatalog([descriptor]);
        var map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));
        var coord = new ChunkCoord(0, 0);
        var edited = new MapContent(
            map.Definition with { AssetPalette = [AssetId.Empty, TileAsset] },
            map.Chunks.SetItem(
                coord,
                SceneFixture.Chunk(
                    coord,
                    SceneFixture.Layer((0, 1, 0, 0, TileFlags.Animated)),
                    TileLayer.Empty)));
        var maps = new MapSceneBuilder(assets);

        MapChunkDrawList chunk = maps.GetChunk(edited, SceneFixture.RevisionA, coord);

        Assert.Single(chunk.Ground.Items);
        Assert.Empty(chunk.GroundWithoutAnimated.Items);
        var template = Assert.Single(chunk.AnimatedTiles);
        Assert.Equal(TileAsset, template.Asset);
        Assert.Equal(SceneLayers.Ground, template.Layer);
    }

    private static DrawSprite AnimatedDraw(
        SceneBuilder builder,
        MapContent map,
        AssetCatalog assets,
        ulong tick)
    {
        SceneFrame frame = builder.Build(new SceneBuildRequest
        {
            Map = map,
            Revision = SceneFixture.RevisionA,
            Camera = new CameraView(0, 0, 1, 32, 320, 320),
            AnimationTick = tick,
            Replica = new ReplicaWorld(),
        });

        return Assert.Single(
            frame.DrawList.Items.OfType<DrawSprite>(),
            sprite => sprite.Asset == TileAsset);
    }
}
