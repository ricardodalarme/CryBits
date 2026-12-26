using CryBits.Content.Pipeline.Session;
using Avalonia.Controls;
using Avalonia.Headless;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Editor.Skia;
using Xunit;

namespace CryBits.Editor.Tests;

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
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(MapTestData.ChunkedBase(), gateway);
        var scene = new MapCanvasSceneBuilder(MapTestData.Assets());

        MapCanvasFrame before = scene.Build(CurrentMap(session), session.BaseRevision, Camera());
        Assert.Equal(1, scene.Chunks.Misses);

        var tile = new TilePosition(3, 3);
        session.Apply(new CryBits.Content.Pipeline.Workspace.Editing.SetTileEdit(
            EditorTestData.MapId,
            TileGeometry.ChunkOf(tile),
            CryBits.Content.Pipeline.Workspace.Documents.MapTileLayer.Ground,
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
    public void Scene_FrameContainsTileSprites()
    {
        var scene = new MapCanvasSceneBuilder(MapTestData.Assets());

        MapCanvasFrame frame = scene.Build(
            MapTestData.MapWithChunks(),
            EditorTestData.BaseRevision,
            Camera());

        Assert.True(frame.CommandCount > 0);
        Assert.Contains(frame.DrawList.Items, static command => command is DrawSprite);
    }

    [Fact]
    public void Scene_KeepsMapCacheIdentityWhenSwitchingMaps()
    {
        var scene = new MapCanvasSceneBuilder(MapTestData.Assets());
        MapContent first = MapTestData.MapWithChunks();
        MapContent second = MapTestData.SecondMap();

        _ = scene.Build(first, EditorTestData.BaseRevision, Camera());
        _ = scene.Build(second, EditorTestData.BaseRevision, Camera());
        Assert.Equal(2, scene.Chunks.Misses);
        Assert.Equal(2, scene.CachedChunkCount);

        _ = scene.Build(first, EditorTestData.BaseRevision, Camera());
        Assert.Equal(1, scene.Chunks.Hits);
    }

    [Fact]
    public void BuildFrame_RebuildsOncePerViewportChange()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(MapTestData.PaintableBase(), gateway);
        using var module = new MapEditorViewModel();
        module.AttachSession(session);
        var invalidations = 0;
        module.Canvas.FrameInvalidated += (_, _) => invalidations++;

        MapCanvasFrame first = module.Canvas.BuildFrame(640, 480)!;
        Assert.Same(first, module.Canvas.BuildFrame(640, 480));
        Assert.Equal(0, invalidations);

        module.Canvas.PanByScreen(1, 0);
        Assert.Equal(1, invalidations);

        MapCanvasFrame second = module.Canvas.BuildFrame(640, 480)!;
        Assert.NotSame(first, second);
        Assert.Same(second, module.Canvas.BuildFrame(640, 480));
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(4, 6)]
    [InlineData(6, 12)]
    public void Viewport_PansOnePixelAtATimeAtRationalZooms(int zoomIndex, int steps)
    {
        var viewport = new MapViewport(640, 480, TileRect.Zero);
        Assert.True(viewport.SetZoom(zoomIndex, 0, 0));
        int origin = viewport.Camera.OriginX;

        for (var step = 0; step < steps; step++)
        {
            viewport.PanByScreen(1, 0);
        }

        Assert.Equal(origin - 32, viewport.Camera.OriginX);
        Assert.Equal(new CanvasPixel(steps, 0), viewport.TileToScreenPixel(TilePosition.Zero));
    }

    [Fact]
    public void Viewport_HitTestsCorrectlyAtANonIntegerZoom()
    {
        var viewport = new MapViewport(640, 480, TileRect.Zero);
        Assert.True(viewport.SetZoom(2, 0, 0));

        Assert.Equal(new TilePosition(0, 0), viewport.ScreenToTile(95, 95));
        Assert.Equal(new TilePosition(1, 1), viewport.ScreenToTile(96, 96));
        Assert.Equal(new TilePosition(-1, -1), viewport.ScreenToTile(-96, -96));
    }

    [Fact]
    public Task Canvas_SubscribesToTheSourceOnlyWhileAttached() => AvaloniaTestHost.Run(() =>
    {
        var source = new CountingCanvasSource();
        var control = new MapCanvasControl { Source = source };
        Assert.False(control.IsSourceSubscribed);

        var window = new Window { Content = control, Width = 64, Height = 64 };
        window.Show();
        AvaloniaTestHost.Pump();
        Assert.True(control.IsSourceSubscribed);
        _ = window.CaptureRenderedFrame();
        Assert.True(source.BuildCount > 0);

        window.Content = null;
        AvaloniaTestHost.Pump();
        Assert.False(control.IsSourceSubscribed);

        int builds = source.BuildCount;
        source.RaiseInvalidated();
        AvaloniaTestHost.Pump();
        Assert.Equal(builds, source.BuildCount);

        window.Close();
    });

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

    private sealed class CountingCanvasSource : IMapCanvasSource
    {
        public int BuildCount { get; private set; }

        public SkiaMapRenderer Renderer => throw new NotSupportedException("The test frame is always null.");

        public event EventHandler? FrameInvalidated;

        public MapCanvasFrame? BuildFrame(int width, int height)
        {
            BuildCount++;
            return null;
        }

        public void SelectTile(int screenX, int screenY)
        {
        }

        public bool ApplyToolAt(int screenX, int screenY, bool beginStroke) => false;

        public void PanByScreen(int deltaX, int deltaY)
        {
        }

        public void ZoomAt(int screenX, int screenY, int direction)
        {
        }

        public void RaiseInvalidated() => FrameInvalidated?.Invoke(this, EventArgs.Empty);
    }

    private static MapContent CurrentMap(IProjectSession session)
    {
        Assert.True(session.TryGetDraftSnapshot(out var snapshot));
        Assert.True(snapshot.Maps.TryGet(EditorTestData.MapId, out MapContent? map));
        return map!;
    }
}
