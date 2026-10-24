using CryBits.Content.Assets;
using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;

namespace CryBits.Rendering.Tests.Scenes;

/// <summary>Per-chunk map draw lists and their revision/edit cache rules.</summary>
public sealed class MapSceneBuilderTests
{
    [Fact]
    public void GetChunk_BuildsGroundAndFringeSprites()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));

        MapChunkDrawList chunk = builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));

        DrawSprite ground = Assert.IsType<DrawSprite>(Assert.Single(chunk.Ground.Items));
        Assert.Equal(SceneFixture.Tileset, ground.Asset);
        Assert.Equal(new RectF(0, 0, 1024, 1024), ground.Destination);
        Assert.Equal(new RectF(0, 0, 32, 32), ground.Source);
        Assert.Equal(SceneLayers.Ground, ground.Layer);
        Assert.Equal(SpriteFlip.Horizontal, ground.Flip);

        DrawSprite fringe = Assert.IsType<DrawSprite>(Assert.Single(chunk.Fringe.Items));
        Assert.Equal(SceneFixture.Fringe, fringe.Asset);
        Assert.Equal(new RectF(1024, 1024, 1024, 1024), fringe.Destination);
        Assert.Equal(new RectF(32, 0, 32, 32), fringe.Source);
        Assert.Equal(SceneLayers.Fringe, fringe.Layer);
        Assert.Equal(SpriteFlip.None, fringe.Flip);
    }

    [Fact]
    public void GetChunk_OffsetsTilesByTheirChunk()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(1, 2));

        MapChunkDrawList chunk = builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(1, 2));

        DrawSprite ground = Assert.IsType<DrawSprite>(Assert.Single(chunk.Ground.Items));
        Assert.Equal(new RectF(32 * 1024, 64 * 1024, 1024, 1024), ground.Destination);
    }

    [Fact]
    public void GetChunk_ReturnsTheSameListOnACacheHit()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));

        MapChunkDrawList first = builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));
        MapChunkDrawList second = builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));

        Assert.Same(first, second);
        Assert.Equal(1, builder.Misses);
        Assert.Equal(1, builder.Hits);
        Assert.Equal(1, builder.CachedChunkCount);
    }

    [Fact]
    public void GetChunk_RebuildsAfterAContentRevisionChange()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));

        MapChunkDrawList first = builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));
        MapChunkDrawList second = builder.GetChunk(map, SceneFixture.RevisionB, new ChunkCoord(0, 0));

        Assert.NotSame(first, second);
        Assert.Equal(SceneFixture.RevisionB, builder.Revision);
        Assert.Equal(1, builder.CachedChunkCount);
        Assert.Equal(2, builder.Misses);
    }

    [Fact]
    public void GetChunk_RebuildsWhenTheSameRevisionPayloadHashChanges()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        var coord = new ChunkCoord(0, 0);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, coord);
        MapChunkDrawList first = builder.GetChunk(map, SceneFixture.RevisionA, coord);

        var editedHash = ContentHash.FromUtf8("crybits.rendering.fixture.chunk.edited");
        MapContent edited = new MapContent(
            map.Definition,
            map.Chunks.SetItem(
                coord,
                SceneFixture.Chunk(coord, editedHash, SceneFixture.Layer((0, 1, 32, 0, TileFlags.None)), SceneFixture.Layer())));

        MapChunkDrawList second = builder.GetChunk(edited, SceneFixture.RevisionA, coord);

        Assert.NotSame(first, second);
        Assert.Equal(2, builder.Misses);
        Assert.Equal(0, builder.Hits);
        Assert.Equal(new RectF(32, 0, 32, 32), Assert.IsType<DrawSprite>(Assert.Single(second.Ground.Items)).Source);
    }

    [Fact]
    public void GetChunk_HitsForAnEqualPayloadHashInANewContentInstance()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        var coord = new ChunkCoord(0, 0);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, coord);
        MapChunkDrawList first = builder.GetChunk(map, SceneFixture.RevisionA, coord);

        MapContent sameContent = new MapContent(
            map.Definition,
            map.Chunks.SetItem(coord, SceneFixture.Chunk(coord)));

        MapChunkDrawList second = builder.GetChunk(sameContent, SceneFixture.RevisionA, coord);

        Assert.Same(first, second);
        Assert.Equal(1, builder.Hits);
    }

    [Fact]
    public void Invalidate_DropsOnlyTheEditedChunk()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0), new ChunkCoord(1, 0));
        builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));
        builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(1, 0));

        int dropped = builder.Invalidate(SceneFixture.MapId, new ChunkCoord(0, 0));

        Assert.Equal(1, dropped);
        Assert.Equal(1, builder.CachedChunkCount);

        MapChunkDrawList rebuilt = builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));
        Assert.Equal(3, builder.Misses);
        Assert.Equal(0, builder.Hits);
        Assert.NotNull(rebuilt);
    }

    [Fact]
    public void Invalidate_WithoutACoordinateDropsTheWholeMap()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0), new ChunkCoord(1, 0));
        builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));
        builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(1, 0));

        int dropped = builder.Invalidate(SceneFixture.MapId);

        Assert.Equal(2, dropped);
        Assert.Equal(0, builder.CachedChunkCount);
    }

    [Fact]
    public void Invalidate_LeavesOtherMapsAlone()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        var otherMapId = new CryBits.Core.Ids.MapId(new Guid("00000000-0000-0000-0000-0000000000d1"));
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));
        MapContent other = SceneFixture.Map(otherMapId, new ChunkCoord(0, 0));
        builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));
        builder.GetChunk(other, SceneFixture.RevisionA, new ChunkCoord(0, 0));

        builder.Invalidate(otherMapId);

        Assert.Equal(1, builder.CachedChunkCount);
    }

    [Fact]
    public void GetChunk_SkipsTilesWhoseAssetIsNotInTheCatalog()
    {
        var paletteWithMissing = new AssetCatalog([SceneFixture.Descriptor(SceneFixture.Fringe, 64, 32)]);
        var builder = new MapSceneBuilder(paletteWithMissing);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));

        MapChunkDrawList chunk = builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));

        Assert.Empty(chunk.Ground.Items);
        Assert.Single(chunk.Fringe.Items);
    }

    [Fact]
    public void GetChunk_EmptyLayersProduceEmptyLists()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));
        map = new MapContent(
            map.Definition,
            map.Chunks.SetItem(
                new ChunkCoord(0, 0),
                SceneFixture.Chunk(new ChunkCoord(0, 0), TileLayer.Empty, TileLayer.Empty)));

        MapChunkDrawList chunk = builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));

        Assert.True(chunk.Ground.IsEmpty);
        Assert.True(chunk.Fringe.IsEmpty);
        Assert.Equal(0, chunk.CommandCount);
    }

    [Fact]
    public void Clear_DropsEveryEntry()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));
        builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(0, 0));

        int dropped = builder.Clear();

        Assert.Equal(1, dropped);
        Assert.Equal(0, builder.CachedChunkCount);
    }

    [Fact]
    public void GetChunk_ThrowsWhenThePayloadIsAbsent()
    {
        var builder = new MapSceneBuilder(SceneFixture.Assets);
        MapContent map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));

        Assert.Throws<KeyNotFoundException>(() => builder.GetChunk(map, SceneFixture.RevisionA, new ChunkCoord(4, 4)));
    }
}
