using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;

namespace CryBits.Rendering.Tests.Scenes;

/// <summary>Map layers are drawn in the order of the map's layer list, ground below fringe.</summary>
public sealed class MapLayerSceneTests
{
    private static readonly ChunkCoord Coord = new(0, 0);
    private static readonly AssetId Animated = new(new Guid("00000000-0000-0000-0000-0000000000f2"));

    private static readonly AssetCatalog Assets = new([
        SceneFixture.Descriptor(SceneFixture.Tileset, 64, 32),
        SceneFixture.Descriptor(SceneFixture.Fringe, 64, 32),
        new AssetDescriptor(
            Animated,
            AssetKind.Animation,
            ContentHash.FromUtf8("animated-layer-tile"),
            32,
            16,
            0,
            0,
            0,
            [new AnimationFrame(0, 0, 16, 16, 4), new AnimationFrame(16, 0, 16, 16, 6)]
        ),
    ]);

    /// <summary>An animated tile on a lower layer does not cover a still tile on a layer above it.</summary>
    [Fact]
    public void Animated_lower_layer_stays_below_a_static_upper_layer()
    {
        var water = new MapLayer(new MapLayerId(1), "Water", MapLayerKind.Ground);
        var deck = new MapLayer(new MapLayerId(3), "Deck", MapLayerKind.Ground);
        var map = Map(
            [water, deck, MapLayer.Defaults[1]],
            (water.Id, SceneFixture.Layer((0, 3, 0, 0, TileFlags.Animated))),
            (deck.Id, SceneFixture.Layer((0, 1, 0, 0, TileFlags.None)))
        );

        Assert.Equal(
            [Animated, SceneFixture.Tileset],
            Drawn(new SceneBuilder(new MapSceneBuilder(Assets), Assets), map)
        );
    }

    /// <summary>Ground layers come before fringe layers whatever their places in the list.</summary>
    [Fact]
    public void Fringe_layers_are_drawn_above_ground_layers()
    {
        var roof = new MapLayer(new MapLayerId(1), "Roof", MapLayerKind.Fringe);
        var floor = new MapLayer(new MapLayerId(2), "Floor", MapLayerKind.Ground);
        var map = Map(
            [roof, floor],
            (roof.Id, SceneFixture.Layer((0, 2, 0, 0, TileFlags.None))),
            (floor.Id, SceneFixture.Layer((0, 1, 0, 0, TileFlags.None)))
        );

        var chunk = new MapSceneBuilder(Assets).GetChunk(map, SceneFixture.RevisionA, Coord);

        Assert.Equal([floor.Id, roof.Id], chunk.Layers.Select(static layer => layer.Id));
        Assert.True(chunk.Layers[0].RenderLayer < chunk.Layers[1].RenderLayer);
    }

    /// <summary>Reordering or changing a kind leaves the chunk hash alone, so the cache must look at the layers.</summary>
    [Fact]
    public void A_new_layer_list_rebuilds_the_cached_chunk()
    {
        var below = new MapLayer(new MapLayerId(1), "Below", MapLayerKind.Ground);
        var above = new MapLayer(new MapLayerId(2), "Above", MapLayerKind.Ground);
        var map = Map(
            [below, above, MapLayer.Defaults[1] with { Id = new MapLayerId(3) }],
            (below.Id, SceneFixture.Layer((0, 1, 0, 0, TileFlags.None))),
            (above.Id, SceneFixture.Layer((0, 2, 0, 0, TileFlags.None)))
        );
        var maps = new MapSceneBuilder(Assets);
        var builder = new SceneBuilder(maps, Assets);
        Assert.Equal([SceneFixture.Tileset, SceneFixture.Fringe], Drawn(builder, map));

        var reordered = new MapContent(
            map.Definition with
            {
                Layers = [above, below, map.Definition.Layers[2]],
            },
            map.Chunks
        );
        Assert.Equal([SceneFixture.Fringe, SceneFixture.Tileset], Drawn(builder, reordered));

        var switched = new MapContent(
            reordered.Definition with
            {
                Layers = [above with { Kind = MapLayerKind.Fringe }, below, map.Definition.Layers[2]],
            },
            map.Chunks
        );
        var chunk = maps.GetChunk(switched, SceneFixture.RevisionA, Coord);

        Assert.Equal(MapLayerKind.Fringe, chunk.Layers.Single(layer => layer.Id == above.Id).Kind);
        Assert.Equal([SceneFixture.Tileset, SceneFixture.Fringe], Drawn(builder, switched));
        Assert.Equal(1, maps.CachedChunkCount);
    }

    private static MapContent Map(ImmutableArray<MapLayer> layers, params (MapLayerId Layer, TileLayer Tiles)[] painted)
    {
        var fixture = SceneFixture.Map(SceneFixture.MapId, Coord);
        var chunk = new MapChunk(
            Coord,
            revision: 1,
            SceneFixture.ChunkHash,
            painted.ToImmutableSortedDictionary(static pair => pair.Layer, static pair => pair.Tiles),
            CollisionMask.Empty
        );
        return new MapContent(
            fixture.Definition with
            {
                Layers = layers,
                AssetPalette = [AssetId.Empty, SceneFixture.Tileset, SceneFixture.Fringe, Animated],
            },
            fixture.Chunks.SetItem(Coord, chunk)
        );
    }

    private static ImmutableArray<AssetId> Drawn(SceneBuilder builder, MapContent map)
    {
        var frame = builder.Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = SceneFixture.RevisionA,
                Camera = new CameraView(0, 0, 1, 32, 320, 320),
            }
        );
        return [.. frame.DrawList.Items.OfType<DrawSprite>().Select(static sprite => sprite.Asset)];
    }
}
