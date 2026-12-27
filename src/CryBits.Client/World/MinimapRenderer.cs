using CryBits.Client.Maps;
using CryBits.Client.MonoGame;
using CryBits.Content.Maps;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace CryBits.Client.World;

/// <summary>
/// Renders the corner minimap into an offscreen <see cref="RenderTarget2D"/> without redrawing the whole
/// map every frame: the static map surface is baked once per map and content revision through the shared
/// <see cref="SceneBuilder"/> (ADR-062), then composited with markers and a round or square frame.
/// </summary>
internal sealed class MinimapRenderer(
    GraphicsDevice device,
    SceneBuilder scenes,
    MonoGameRenderer renderer,
    SpriteBatch batch) : IDisposable
{
    private static readonly Color VoidColor = new(18, 20, 30, 242);
    private static readonly Color BorderColor = new(104, 116, 156, 255);
    private static readonly Color InnerShadowColor = new(10, 12, 20, 220);

    private static readonly BlendState AlphaMaskBlend = new()
    {
        ColorSourceBlend = Blend.Zero,
        ColorDestinationBlend = Blend.SourceAlpha,
        ColorBlendFunction = BlendFunction.Add,
        AlphaSourceBlend = Blend.Zero,
        AlphaDestinationBlend = Blend.SourceAlpha,
        AlphaBlendFunction = BlendFunction.Add,
    };

    private readonly DrawListBuilder _markers = new();
    private readonly List<MinimapMark> _placed = [];
    private readonly List<MinimapExit> _shownExits = [];

    private Texture2D? _fog;
    private (MapId Map, int Version, TileRect Bounds) _fogDrawn;

    private RenderTarget2D? _bakedMap;
    private MapId _bakedMapId;
    private ContentRevision _bakedRevision;
    private AssetId? _bakedPicture;
    private ImmutableArray<MinimapExit> _exits = [];

    private RenderTarget2D? _viewTarget;
    private RenderTarget2D? _wholeTarget;
    private Texture2D? _circleMask;
    private Texture2D? _circleBorder;
    private Texture2D? _squareBorder;
    private int _viewPixels;

    /// <summary>
    /// Updates and returns the offscreen minimap texture for the current frame, or <see langword="null"/>
    /// when the minimap is hidden.
    /// </summary>
    public Texture2D? Render(
        MapContent map,
        ContentRevision revision,
        WorldPosition playerPosition,
        Direction playerFacing,
        int zoom,
        bool round,
        int interfaceScale,
        IReadOnlyList<MinimapMark> marks,
        MapMarkBook book)
    {
        if (!map.Definition.Minimap.Enabled)
        {
            return null;
        }

        int scale = Math.Clamp(interfaceScale, 1, 3);
        int viewPixels = MinimapWindow.SurfaceSize * scale;
        EnsureBakedMap(map, revision);
        EnsureViewResources(viewPixels, scale);

        if (_bakedMap is null || _viewTarget is null)
        {
            return null;
        }

        renderer.BeginFrame();
        device.SetRenderTarget(_viewTarget);
        device.Clear(VoidColor);

        // Draw the zoomed window of the cached map texture.
        WorldPosition focus = MinimapSceneBuilder.Focus(map.Definition.Bounds, playerPosition, zoom, round);
        RectF mapDest = MinimapSceneBuilder.MapDestinationInView(
            map.Definition.Bounds,
            focus,
            viewPixels,
            zoom);
        var destination = new Rectangle(
            (int)MathF.Round(mapDest.X),
            (int)MathF.Round(mapDest.Y),
            Math.Max(1, (int)MathF.Round(mapDest.Width)),
            Math.Max(1, (int)MathF.Round(mapDest.Height)));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        batch.Draw(_bakedMap, destination, Color.White);
        batch.End();
        CoverUnexplored(map.Definition, book, destination);

        // Draw shared DrawList markers (exits + player directional arrow) with MonoGameRenderer.
        var pixelCamera = new CameraView(0, 0, 1, 1, viewPixels, viewPixels);
        _markers.Clear();
        _placed.Clear();
        _placed.AddRange(marks);
        MinimapSceneBuilder.AppendMarkers(
            _markers,
            playerPosition,
            playerFacing,
            CollectionsMarshal.AsSpan(_shownExits),
            viewPixels,
            zoom,
            round,
            scale,
            CollectionsMarshal.AsSpan(_placed),
            focus);
        renderer.Draw(_markers.Build(), pixelCamera);

        // Mask corners to premultiplied transparent when round, then draw the border frame.
        if (round && _circleMask is not null && _circleBorder is not null)
        {
            batch.Begin(SpriteSortMode.Immediate, AlphaMaskBlend, SamplerState.LinearClamp);
            batch.Draw(_circleMask, Vector2.Zero, Color.White);
            batch.End();

            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
            batch.Draw(_circleBorder, Vector2.Zero, Color.White);
            batch.End();
        }
        else if (_squareBorder is not null)
        {
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
            batch.Draw(_squareBorder, Vector2.Zero, Color.White);
            batch.End();
        }

        renderer.BeginFrame();
        return _viewTarget;
    }

    /// <summary>Draws the whole map with its marks for the map window, from the same baked surface.</summary>
    public Texture2D? RenderWhole(
        MapContent map,
        ContentRevision revision,
        WorldPosition playerPosition,
        Direction playerFacing,
        int width,
        int height,
        int interfaceScale,
        IReadOnlyList<MinimapMark> marks,
        WorldPosition? chosen,
        MapMarkBook book)
    {
        if (!map.Definition.Minimap.Enabled || width <= 0 || height <= 0)
        {
            return null;
        }

        EnsureBakedMap(map, revision);
        if (_bakedMap is null)
        {
            return null;
        }

        if (_wholeTarget is null || _wholeTarget.Width != width || _wholeTarget.Height != height)
        {
            _wholeTarget?.Dispose();
            _wholeTarget = new RenderTarget2D(
                device,
                width,
                height,
                mipMap: false,
                SurfaceFormat.Color,
                DepthFormat.None,
                preferredMultiSampleCount: 0,
                RenderTargetUsage.PreserveContents);
        }

        MapFit fit = MinimapSceneBuilder.Fit(map.Definition.Bounds, width, height);
        renderer.BeginFrame();
        device.SetRenderTarget(_wholeTarget);
        device.Clear(VoidColor);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        var whole = new Rectangle((int)fit.Left, (int)fit.Top, (int)fit.Width, (int)fit.Height);
        batch.Draw(_bakedMap, whole, Color.White);
        batch.End();
        CoverUnexplored(map.Definition, book, whole);

        _markers.Clear();
        _placed.Clear();
        _placed.AddRange(marks);
        MinimapSceneBuilder.AppendMapMarkers(
            _markers,
            fit,
            playerPosition,
            playerFacing,
            CollectionsMarshal.AsSpan(_shownExits),
            Math.Clamp(interfaceScale, 1, 3),
            CollectionsMarshal.AsSpan(_placed),
            chosen);
        renderer.Draw(_markers.Build(), new CameraView(0, 0, 1, 1, width, height));
        renderer.BeginFrame();
        return _wholeTarget;
    }

    public void Dispose()
    {
        _fog?.Dispose();
        _wholeTarget?.Dispose();
        _bakedMap?.Dispose();
        _viewTarget?.Dispose();
        _circleMask?.Dispose();
        _circleBorder?.Dispose();
        _squareBorder?.Dispose();
    }

    // One pixel per explored cell, stretched over the map so the edge of the fog is soft. Exits under it are
    // left out of the markers that follow.
    private void CoverUnexplored(MapDefinition definition, MapMarkBook book, Rectangle map)
    {
        _shownExits.Clear();
        foreach (MinimapExit exit in _exits)
        {
            if (book.IsSeen(exit.Position))
            {
                _shownExits.Add(exit);
            }
        }

        if (!book.HasFog)
        {
            return;
        }

        TileRect bounds = definition.Bounds;
        int left = ExploredCells.CellOf(bounds.X);
        int top = ExploredCells.CellOf(bounds.Y);
        int columns = ExploredCells.CellOf(bounds.X + Math.Max(1, bounds.Width) - 1) - left + 1;
        int rows = ExploredCells.CellOf(bounds.Y + Math.Max(1, bounds.Height) - 1) - top + 1;
        var drawn = (definition.Id, book.FogVersion, bounds);
        if (_fog is null || _fogDrawn != drawn)
        {
            var pixels = new Color[columns * rows];
            var cover = Premultiply(VoidColor, 1f);
            cover.A = byte.MaxValue;
            for (var y = 0; y < rows; y++)
            {
                for (var x = 0; x < columns; x++)
                {
                    pixels[(y * columns) + x] = book.IsCellSeen(left + x, top + y) ? Color.Transparent : cover;
                }
            }

            if (_fog is null || _fog.Width != columns || _fog.Height != rows)
            {
                _fog?.Dispose();
                _fog = new Texture2D(device, columns, rows);
            }

            _fog.SetData(pixels);
            _fogDrawn = drawn;
        }

        float perTileAcross = map.Width / (float)Math.Max(1, bounds.Width);
        float perTileDown = map.Height / (float)Math.Max(1, bounds.Height);
        var position = new Vector2(
            map.X + (((left * ExploredCells.CellTiles) - bounds.X) * perTileAcross),
            map.Y + (((top * ExploredCells.CellTiles) - bounds.Y) * perTileDown));
        var scale = new Vector2(ExploredCells.CellTiles * perTileAcross, ExploredCells.CellTiles * perTileDown);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        batch.Draw(_fog, position, null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        batch.End();
    }

    private void EnsureBakedMap(MapContent map, ContentRevision revision)
    {
        MapDefinition definition = map.Definition;
        if (_bakedMap is not null
            && _bakedMapId == definition.Id
            && _bakedRevision == revision
            && _bakedPicture == definition.Minimap.Picture)
        {
            return;
        }

        SceneFrame frame = MinimapSceneBuilder.BuildMapSurface(scenes, map, revision);
        int width = frame.Camera.ViewportWidth;
        int height = frame.Camera.ViewportHeight;
        if (_bakedMap is null || _bakedMap.Width != width || _bakedMap.Height != height)
        {
            _bakedMap?.Dispose();
            _bakedMap = new RenderTarget2D(
                device,
                width,
                height,
                mipMap: false,
                SurfaceFormat.Color,
                DepthFormat.None,
                preferredMultiSampleCount: 0,
                RenderTargetUsage.PreserveContents);
        }

        renderer.BeginFrame();
        device.SetRenderTarget(_bakedMap);
        device.Clear(VoidColor);
        renderer.Draw(frame);
        renderer.BeginFrame();

        _bakedMapId = definition.Id;
        _bakedRevision = revision;
        _bakedPicture = definition.Minimap.Picture;
        _exits = MinimapSceneBuilder.CollectExits(definition);
    }

    private void EnsureViewResources(int viewPixels, int scale)
    {
        if (_viewTarget is not null && _viewPixels == viewPixels)
        {
            return;
        }

        _viewTarget?.Dispose();
        _circleMask?.Dispose();
        _circleBorder?.Dispose();
        _squareBorder?.Dispose();

        _viewPixels = viewPixels;
        _viewTarget = new RenderTarget2D(
            device,
            viewPixels,
            viewPixels,
            mipMap: false,
            SurfaceFormat.Color,
            DepthFormat.None,
            preferredMultiSampleCount: 0,
            RenderTargetUsage.PreserveContents);

        _circleMask = BuildCircleMask(device, viewPixels);
        _circleBorder = BuildCircleBorder(device, viewPixels, scale);
        _squareBorder = BuildSquareBorder(device, viewPixels, scale);
    }

    private static Texture2D BuildCircleMask(GraphicsDevice device, int size)
    {
        var pixels = new Color[size * size];
        float center = (size - 1) * 0.5f;
        float radius = (size * 0.5f) - 1.5f;
        for (var y = 0; y < size; y++)
        {
            float dy = y - center;
            for (var x = 0; x < size; x++)
            {
                float dx = x - center;
                float dist = MathF.Sqrt((dx * dx) + (dy * dy));
                float alpha = Math.Clamp(radius + 0.5f - dist, 0f, 1f);
                var byteAlpha = (byte)MathF.Round(alpha * 255f);
                pixels[(y * size) + x] = new Color(byteAlpha, byteAlpha, byteAlpha, byteAlpha);
            }
        }

        var texture = new Texture2D(device, size, size);
        texture.SetData(pixels);
        return texture;
    }

    private static Texture2D BuildCircleBorder(GraphicsDevice device, int size, int scale)
    {
        var pixels = new Color[size * size];
        float center = (size - 1) * 0.5f;
        float outer = (size * 0.5f) - 0.5f;
        float borderThickness = Math.Max(1.5f, 1.8f * scale);
        float inner = outer - borderThickness;
        float shadowInner = inner - Math.Max(1f, scale);

        for (var y = 0; y < size; y++)
        {
            float dy = y - center;
            for (var x = 0; x < size; x++)
            {
                float dx = x - center;
                float dist = MathF.Sqrt((dx * dx) + (dy * dy));
                if (dist <= outer + 0.5f && dist >= inner - 0.5f)
                {
                    float outerCoverage = Math.Clamp(outer + 0.5f - dist, 0f, 1f);
                    float innerCoverage = Math.Clamp(dist - (inner - 0.5f), 0f, 1f);
                    pixels[(y * size) + x] = Premultiply(BorderColor, outerCoverage * innerCoverage);
                }
                else if (dist < inner && dist >= shadowInner)
                {
                    pixels[(y * size) + x] = Premultiply(InnerShadowColor, 1f);
                }
            }
        }

        var texture = new Texture2D(device, size, size);
        texture.SetData(pixels);
        return texture;
    }

    private static Texture2D BuildSquareBorder(GraphicsDevice device, int size, int scale)
    {
        var pixels = new Color[size * size];
        int border = Math.Max(1, 2 * scale);
        int shadow = border + Math.Max(1, scale);
        Color premultipliedBorder = Premultiply(BorderColor, 1f);
        Color premultipliedShadow = Premultiply(InnerShadowColor, 1f);

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                int edge = Math.Min(Math.Min(x, size - 1 - x), Math.Min(y, size - 1 - y));
                if (edge < border)
                {
                    pixels[(y * size) + x] = premultipliedBorder;
                }
                else if (edge < shadow)
                {
                    pixels[(y * size) + x] = premultipliedShadow;
                }
            }
        }

        var texture = new Texture2D(device, size, size);
        texture.SetData(pixels);
        return texture;
    }

    private static Color Premultiply(Color color, float coverage)
    {
        float a = (color.A / 255f) * Math.Clamp(coverage, 0f, 1f);
        return new Color(
            (byte)MathF.Round(color.R * a),
            (byte)MathF.Round(color.G * a),
            (byte)MathF.Round(color.B * a),
            (byte)MathF.Round(255f * a));
    }
}
