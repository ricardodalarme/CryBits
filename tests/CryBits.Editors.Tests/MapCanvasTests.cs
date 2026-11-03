using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Editors.Modules.Maps;
using CryBits.Editors.Rendering;
using CryBits.Editors.Services;
using CryBits.Rendering.Camera;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The Skia map canvas: chunk virtualization, draw-list caching, and the integer viewport transform.
/// </summary>
public sealed class MapCanvasTests
{
    [Fact]
    public void Scene_RequestsOnlyTheChunksTheCameraCanSee()
    {
        var scene = new MapCanvasSceneBuilder(MapTestData.Assets());
        MapContent map = MapTestData.MapWithChunks();

        MapCanvasFrame frame = scene.Build(map, EditorTestData.BaseRevision, Camera());

        Assert.Equal([MapTestData.FirstChunk], frame.RequestedChunks.ToArray());
        Assert.Equal(1, frame.VisibleChunkCount);
        Assert.Equal(1, scene.Chunks.Misses);
        Assert.Equal(0, scene.Chunks.Hits);
    }

    [Fact]
    public void Scene_HitsTheCacheForAnUnchangedChunk()
    {
        var scene = new MapCanvasSceneBuilder(MapTestData.Assets());
        MapContent map = MapTestData.MapWithChunks();

        MapCanvasFrame first = scene.Build(map, EditorTestData.BaseRevision, Camera());
        MapCanvasFrame second = scene.Build(map, EditorTestData.BaseRevision, Camera());

        Assert.Equal(first.CommandCount, second.CommandCount);
        Assert.Equal(1, scene.Chunks.Misses);
        Assert.Equal(1, scene.Chunks.Hits);
        Assert.Equal(1, scene.CachedChunkCount);
    }

    [Fact]
    public void Scene_MissesOnASameRevisionEditAndKeepsOneEntryPerChunk()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(MapTestData.ChunkedBase(), gateway, "test-editor");
        var scene = new MapCanvasSceneBuilder(MapTestData.Assets());

        MapCanvasFrame before = scene.Build(CurrentMap(session), session.BaseRevision, Camera());
        Assert.Equal(1, scene.Chunks.Misses);

        var tile = new TilePosition(3, 3);
        session.Apply(new CryBits.Content.Workspace.Editing.SetTileEdit(
            EditorTestData.MapId,
            TileGeometry.ChunkOf(tile),
            CryBits.Content.Workspace.Documents.MapTileLayer.Ground,
            TileGeometry.LocalIndex(tile),
            new MapTile(0, 4, 0, TileFlags.None)));

        MapCanvasFrame after = scene.Build(CurrentMap(session), session.BaseRevision, Camera());

        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(2, scene.Chunks.Misses);
        Assert.Equal(0, scene.Chunks.Hits);
        Assert.Equal(1, scene.CachedChunkCount);

        _ = scene.Build(CurrentMap(session), session.BaseRevision, Camera());
        Assert.Equal(1, scene.Chunks.Hits);
    }

    [Fact]
    public void Scene_DropsTheCacheOnARevisionChange()
    {
        var scene = new MapCanvasSceneBuilder(MapTestData.Assets());
        MapContent map = MapTestData.MapWithChunks();

        _ = scene.Build(map, EditorTestData.BaseRevision, Camera());
        Assert.Equal(1, scene.Chunks.Misses);

        _ = scene.Build(map, EditorTestData.OtherRevision, Camera());
        Assert.Equal(2, scene.Chunks.Misses);
        Assert.Equal(1, scene.CachedChunkCount);

        _ = scene.Build(map, EditorTestData.OtherRevision, Camera());
        Assert.Equal(1, scene.Chunks.Hits);
    }

    [Fact]
    public void Viewport_ZoomsAroundTheAnchorWithoutMovingTheWorldUnderIt()
    {
        var viewport = new MapViewport(640, 480, TileRect.Zero);
        TilePosition before = viewport.ScreenToTile(320, 240);

        Assert.True(viewport.ZoomBy(1, 320, 240));

        Assert.Equal(before, viewport.ScreenToTile(320, 240));
        Assert.Equal(2, viewport.Zoom);
        Assert.Equal(0, viewport.Camera.OriginX % 16);
        Assert.Equal(0, viewport.Camera.OriginY % 16);
    }

    [Fact]
    public void Viewport_PansByWholePixelsAndStaysOnThePixelGrid()
    {
        var viewport = new MapViewport(640, 480, TileRect.Zero);
        Assert.Equal(new TilePosition(0, 0), viewport.ScreenToTile(0, 0));

        viewport.PanByScreen(32, 32);

        Assert.Equal(new TilePosition(-1, -1), viewport.ScreenToTile(0, 0));
        Assert.Equal(0, viewport.Camera.OriginX % 32);
        Assert.Equal(0, viewport.Camera.OriginY % 32);
    }

    [Fact]
    public void Viewport_ConvertsWorldAndScreenAtIntegerTileBoundaries()
    {
        var viewport = new MapViewport(640, 480, TileRect.Zero);

        Assert.Equal(new CanvasPixel(32, 32), viewport.TileToScreenPixel(new TilePosition(1, 1)));
        Assert.Equal(new TilePosition(0, 0), viewport.ScreenToTile(31, 31));
        Assert.Equal(new TilePosition(1, 1), viewport.ScreenToTile(32, 32));
        Assert.Equal(new TilePosition(-1, -1), viewport.ScreenToTile(-1, -1));
    }

    [Fact]
    public void Viewport_ClampsPanningToTheMapBounds()
    {
        var viewport = new MapViewport(640, 480, new TileRect(0, 0, 64, 64));

        viewport.PanByScreen(-20_000, -20_000);

        int viewportWidthUnits = viewport.ViewportWidth * MapViewport.WorldUnitsPerPixel;
        int viewportHeightUnits = viewport.ViewportHeight * MapViewport.WorldUnitsPerPixel;
        Assert.InRange(viewport.Camera.OriginX, 0, (64 * WorldUnits.PerTile) - viewportWidthUnits);
        Assert.InRange(viewport.Camera.OriginY, 0, (64 * WorldUnits.PerTile) - viewportHeightUnits);
    }

    private static CameraView Camera() => new(0, 0, 1, MapViewport.TilePixels, 640, 480);

    private static MapContent CurrentMap(IEditorWorkspaceSession session)
    {
        Assert.True(session.TryGetDraftSnapshot(out var snapshot));
        Assert.True(snapshot.Maps.TryGet(EditorTestData.MapId, out MapContent? map));
        return map!;
    }
}
