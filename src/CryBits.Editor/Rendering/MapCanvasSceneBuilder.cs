using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;

namespace CryBits.Editor.Rendering;

/// <summary>
/// One map frame built for the editor canvas.
/// </summary>
/// <remarks>
/// The frame carries the immutable draw list together with the camera and revision it was built for,
/// plus the chunk coordinates the pass actually requested. The coordinate list is what makes the
/// virtualization observable: an invisible chunk is never queried, cached, or built.
/// </remarks>
/// <param name="DrawList">The ordered draw commands for the viewport.</param>
/// <param name="Camera">The camera the commands were culled and transformed for.</param>
/// <param name="Revision">The content revision the map data came from.</param>
/// <param name="RequestedChunks">The chunks this pass visited, in manifest order.</param>
public sealed record MapCanvasFrame(
    DrawList DrawList,
    CameraView Camera,
    ContentRevision Revision,
    ImmutableArray<ChunkCoord> RequestedChunks
)
{
    /// <summary>The number of chunks that contributed to the frame.</summary>
    public int VisibleChunkCount => RequestedChunks.IsDefault ? 0 : RequestedChunks.Length;

    /// <summary>The number of draw commands in the frame.</summary>
    public int CommandCount => DrawList.Count;
}

/// <summary>
/// Builds a chunk-virtualized map draw list for the editor canvas.
/// </summary>
/// <remarks>
/// <para>
/// The builder reuses <see cref="MapSceneBuilder"/> for the per-chunk draw lists, so a chunk is built
/// once per <c>(map, revision, chunk coordinate, chunk hash)</c>. A same-revision edit changes the
/// chunk hash and therefore misses the cache; a revision change drops every entry. This builder only
/// adds the editor-specific part: a camera-first pass that walks the manifest and queries the chunks
/// that intersect the visible world.
/// </para>
/// <para>
/// Invisible chunks are skipped before the cache is asked for them, so panning a large map never
/// builds the off-screen part of it. The ground lists are emitted first, then the fringe lists, which
/// matches <see cref="SceneBuilder"/> and keeps the editor and the game on the same layer order.
/// </para>
/// </remarks>
public sealed class MapCanvasSceneBuilder
{
    /// <summary>Creates a builder over the assets of the active content revision.</summary>
    /// <param name="assets">The asset catalog used to reject tiles whose asset is not renderable.</param>
    /// <param name="tileSize">The tile size of the game.</param>
    /// <exception cref="ArgumentNullException"><paramref name="assets"/> is <see langword="null"/>.</exception>
    public MapCanvasSceneBuilder(AssetCatalog assets, int tileSize = MapViewport.TilePixels)
    {
        Chunks = new MapSceneBuilder(assets, tileSize);
    }

    /// <summary>The shared per-chunk cache.</summary>
    public MapSceneBuilder Chunks { get; }

    /// <summary>The chunk lists currently cached.</summary>
    public int CachedChunkCount => Chunks.CachedChunkCount;

    /// <summary>Builds one camera frame.</summary>
    /// <param name="map">The drafted map to draw.</param>
    /// <param name="revision">The content revision the draft materializes under.</param>
    /// <param name="camera">The camera to build for.</param>
    /// <returns>The frame and the chunks it requested.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The camera has a non-positive zoom or viewport.</exception>
    /// <param name="overlay">Markers and characters drawn over the tiles.</param>
    /// <param name="showGround">Whether the ground layer is drawn.</param>
    /// <param name="showFringe">Whether the fringe layer is drawn.</param>
    public MapCanvasFrame Build(
        MapContent map,
        ContentRevision revision,
        CameraView camera,
        IEnumerable<DrawCommand>? overlay = null,
        bool showGround = true,
        bool showFringe = true
    )
    {
        ValidateCamera(camera);

        var requested = ImmutableArray.CreateBuilder<ChunkCoord>();

        foreach (var entry in map.Definition.Chunks.All)
        {
            if (!IsVisible(entry.Coord, camera) || !map.TryGetChunk(entry.Coord, out _))
            {
                continue;
            }

            requested.Add(entry.Coord);
        }

        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(camera));

        var layers = new List<MapChunkDrawList>(requested.Count);
        for (var index = 0; index < requested.Count; index++)
        {
            // One cache lookup per chunk: the ground and fringe lists come from the same cached entry.
            layers.Add(Chunks.GetChunk(map, revision, requested[index]));
        }

        for (var index = 0; showGround && index < layers.Count; index++)
        {
            builder.AddRange(layers[index].Ground);
        }

        for (var index = 0; showFringe && index < layers.Count; index++)
        {
            builder.AddRange(layers[index].Fringe);
        }

        foreach (var command in overlay ?? [])
        {
            builder.Add(command);
        }

        return new MapCanvasFrame(builder.Build(), camera, revision, requested.ToImmutable());
    }

    /// <summary>Drops one chunk, or every chunk of a map, after an edit.</summary>
    /// <param name="map">The map that changed.</param>
    /// <param name="coord">The changed chunk, or <see langword="null"/> to drop the whole map.</param>
    /// <returns>The number of cached lists that were dropped.</returns>
    public int Invalidate(MapId map, ChunkCoord? coord = null) => Chunks.Invalidate(map, coord);

    /// <summary>Drops every chunk list built from a previous content revision.</summary>
    /// <param name="revision">The revision the canvas is switching to.</param>
    public void Activate(ContentRevision revision) => Chunks.Activate(revision);

    /// <summary>Rejects a default or zero-sized camera before it reaches a backend.</summary>
    /// <param name="camera">The camera to validate.</param>
    /// <exception cref="ArgumentException">The camera has a non-positive zoom or viewport.</exception>
    private static void ValidateCamera(CameraView camera)
    {
        if (
            camera.ZoomNumerator <= 0
            || camera.ZoomDenominator <= 0
            || camera.ViewportWidth <= 0
            || camera.ViewportHeight <= 0
        )
        {
            throw new ArgumentException(
                "The editor canvas camera must have a positive zoom and viewport.",
                nameof(camera)
            );
        }
    }

    /// <summary>Returns whether a chunk rectangle overlaps the visible world.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="camera">The camera the frame is built for.</param>
    /// <returns><see langword="true"/> when any part of the chunk is visible.</returns>
    private static bool IsVisible(ChunkCoord coord, CameraView camera)
    {
        var visibleRight =
            camera.OriginX + CeilDiv((long)camera.ViewportWidth * camera.ZoomDenominator, camera.ZoomNumerator);
        var visibleBottom =
            camera.OriginY + CeilDiv((long)camera.ViewportHeight * camera.ZoomDenominator, camera.ZoomNumerator);

        var chunkX = (long)coord.X * WorldUnits.ChunkSize;
        var chunkY = (long)coord.Y * WorldUnits.ChunkSize;
        var chunkRight = chunkX + WorldUnits.ChunkSize;
        var chunkBottom = chunkY + WorldUnits.ChunkSize;

        return chunkX < visibleRight
            && camera.OriginX < chunkRight
            && chunkY < visibleBottom
            && camera.OriginY < chunkBottom;
    }

    /// <summary>Divides and rounds towards positive infinity.</summary>
    private static long CeilDiv(long value, long divisor)
    {
        var quotient = value / divisor;
        if (value % divisor > 0)
        {
            quotient++;
        }

        return quotient;
    }
}
