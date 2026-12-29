using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;
using CryBits.Editor.Skia;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Text;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The canvas of the Maps module: camera, cached frame and what is drawn over the tiles.</summary>
public sealed class MapCanvasView : ViewModelBase, IMapCanvasSource, IDisposable
{
    private readonly MapDraft _draft;
    private readonly MapEditorViewModel _editor;
    private AssetCatalog _sceneAssets = AssetCatalog.Empty;

    internal MapCanvasView(MapDraft draft, MapEditorViewModel editor, IAssetImageSource assetImages)
    {
        _draft = draft;
        _editor = editor;
        _assetImages = assetImages;
        Viewport = new MapViewport(800, 600, TileRect.Zero);
        FitMapCommand = new RelayCommand(() =>
        {
            if (Viewport.Fit())
            {
                Invalidate();
            }
        });
    }

    private readonly IAssetImageSource _assetImages;
    private MapCanvasSceneBuilder _scene = new(AssetCatalog.Empty);
    private MapCanvasFrame? _frame;
    private SkiaImageCache? _images;
    private readonly LightField _lightField = new();

    /// <inheritdoc />
    public event EventHandler? FrameInvalidated;

    /// <summary>The canvas zoom and pan state.</summary>
    public MapViewport Viewport { get; }

    /// <summary>Shows the whole map.</summary>
    public RelayCommand FitMapCommand { get; }

    /// <summary>The number of chunk draw lists currently cached for the selected map.</summary>
    public int CachedChunkCount => _scene.CachedChunkCount;

    /// <summary>The edge of one tile of the open game, in art pixels.</summary>
    public int TileSize { get; private set; } = MapViewport.TilePixels;

    /// <summary>Whether the canvas draws the map's darkness, lights, weather and fog as players see them.</summary>
    public bool ShowLighting
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Invalidate();
            }
        }
    } = true;

    /// <inheritdoc />
    [AllowNull]
    public SkiaMapRenderer Renderer
    {
        get =>
            field ??= new SkiaMapRenderer(
                _images ??= new SkiaImageCache(_assetImages, new SkiaImageFactory()),
                FontAtlasCatalog.Empty
            );
        private set;
    }

    /// <inheritdoc />
    public MapCanvasFrame? BuildFrame(int width, int height)
    {
        Viewport.Resize(width, height);

        if (_draft.Map is null)
        {
            return null;
        }

        if (_frame is null || _frame.Revision != _draft.Revision || _frame.Camera != Viewport.Camera)
        {
            _frame = _scene.Build(_draft.Map, _draft.Revision, Viewport.Camera, Overlay(_draft.Map));
        }

        return _frame;
    }

    /// <inheritdoc />
    public void SelectTile(int screenX, int screenY) =>
        _editor.Inspector.SelectTile(Viewport.ScreenToTile(screenX, screenY));

    /// <inheritdoc />
    public void PanByScreen(int deltaX, int deltaY)
    {
        Viewport.PanByScreen(deltaX, deltaY);
        Invalidate();
    }

    /// <inheritdoc />
    public void ZoomAt(int screenX, int screenY, int direction)
    {
        if (Viewport.ZoomBy(direction, screenX, screenY))
        {
            Invalidate();
        }
    }

    // The sky and the dark as players see them, standing still.
    private ImmutableArray<DrawCommand> Atmosphere(MapContent map)
    {
        var environment = map.Definition.Environment;
        var view = Viewport.Camera.VisibleWorld;
        var pixel = Math.Max(1, _scene.Chunks.ToWorldUnits(1));
        var builder = new DrawListBuilder();
        if (environment.FogTexture is { } fog && _draft.Assets.TryGet(fog, out var picture))
        {
            WeatherField.AddFog(
                builder,
                view,
                pixel,
                fog,
                picture.Width,
                picture.Height,
                environment.FogOpacity / 100f,
                0
            );
        }

        var darkness = environment.Darkness;
        if (
            !environment.Indoors
            && environment.Weather is { } id
            && _draft.Definitions.Weathers.TryGet(id, out var weather)
        )
        {
            if (weather.FogPicture is { } mist && _draft.Assets.TryGet(mist, out var drawn))
            {
                WeatherField.AddFog(
                    builder,
                    view,
                    pixel,
                    mist,
                    drawn.Width,
                    drawn.Height,
                    weather.FogOpacity / 100f,
                    0
                );
            }

            WeatherField.AddParticles(builder, view, pixel, weather, seconds: 0, amount: 1);
            darkness = 100 - ((100 - darkness) * (100 - weather.Darkness) / 100);
        }

        if (darkness > 0)
        {
            _lightField.Add(
                builder,
                view,
                WorldUnits.PerTile / 4,
                LightField.Darkness(darkness),
                LightSource.FromTiles(map),
                tick: 0
            );
        }

        return builder.Build().Items;
    }

    /// <summary>What the tiles do not show: characters, warps, the player start and blocked tiles.</summary>
    private IEnumerable<DrawCommand> Overlay(MapContent map)
    {
        if (ShowLighting)
        {
            foreach (var command in Atmosphere(map))
            {
                yield return command;
            }
        }

        if (_editor.ActiveTool == MapToolKind.Collision)
        {
            foreach (var chunk in map.Chunks.Values)
            {
                var origin = chunk.Coord.ToTileRect();
                for (var index = 0; index < TileLayer.Length; index++)
                {
                    var x = index % ChunkCoord.SizeInTiles;
                    var y = index / ChunkCoord.SizeInTiles;
                    if (chunk.Collision.IsBlocked(x, y))
                    {
                        yield return Marker(new TilePosition(origin.X + x, origin.Y + y), new Rgba(230, 70, 60, 110));
                    }
                }
            }
        }

        foreach (var command in Floors(map))
        {
            yield return command;
        }

        foreach (var area in map.Definition.Areas)
        {
            var color = area.Kind switch
            {
                MapAreaKind.Warp => new Rgba(70, 140, 255, 70),
                MapAreaKind.Event => new Rgba(255, 170, 40, 70),
                MapAreaKind.Indoors => new Rgba(190, 130, 255, 70),
                _ => new Rgba(80, 220, 120, 70),
            };
            yield return new DrawQuad(
                RectF.FromWorld(area.Rect.X, area.Rect.Y, area.Rect.Width, area.Rect.Height),
                color,
                SceneLayers.Overlays,
                area.Rect.Y
            );
        }

        foreach (var warp in map.Definition.Warps)
        {
            yield return Marker(warp.From, new Rgba(70, 140, 255, 150));
        }

        foreach (var spawn in map.Definition.Spawns)
        {
            yield return Marker(spawn.Position, new Rgba(80, 230, 120, 150));
        }

        foreach (var placed in map.Definition.Events)
        {
            var look =
                _draft.Definitions.Events.TryGet(placed.Event, out var definition) && definition.Pages.Length > 0
                    ? definition.Pages[0].Picture
                    : AssetId.Empty;
            if (look.IsEmpty || !_draft.Assets.TryGet(look, out var picture))
            {
                yield return Marker(placed.Position, new Rgba(255, 120, 200, 170));
                continue;
            }

            var at = placed.Position.ToWorld();
            yield return new DrawSprite(
                look,
                RectF.FromWorld(
                    at.X,
                    at.Y,
                    _scene.Chunks.ToWorldUnits(picture.Width),
                    _scene.Chunks.ToWorldUnits(picture.Height)
                ),
                new RectF(0, 0, picture.Width, picture.Height),
                SceneLayers.Characters,
                at.Y,
                Rgba.White,
                SpriteFlip.None
            );
        }

        foreach (var placement in map.Definition.Npcs)
        {
            if (
                !_draft.Definitions.Npcs.TryGet(placement.Npc, out var npc)
                || !_draft.Assets.TryGet(npc.Sprite, out var sprite)
            )
            {
                yield return Marker(placement.Position, new Rgba(255, 190, 40, 180));
                continue;
            }

            // A sheet shows its standing frame facing down; any other image is shown whole.
            var frame = sprite.Frames.Length == 12 ? sprite.Frames[6] : default;
            var source =
                sprite.Frames.Length == 12
                    ? new RectF(frame.X, frame.Y, frame.Width, frame.Height)
                    : new RectF(0, 0, sprite.Width, sprite.Height);
            var world = placement.Position.ToWorld();
            yield return new DrawSprite(
                npc.Sprite,
                RectF.FromWorld(
                    world.X,
                    world.Y,
                    _scene.Chunks.ToWorldUnits((int)source.Width),
                    _scene.Chunks.ToWorldUnits((int)source.Height)
                ),
                source,
                SceneLayers.Characters,
                world.Y,
                Rgba.White,
                SpriteFlip.None
            );
        }
    }

    // A bridge is shaded with a rail on two sides; stairs are three steps. Shape tells them apart, not only colour.
    private static IEnumerable<DrawCommand> Floors(MapContent map)
    {
        foreach (var chunk in map.Chunks.Values)
        {
            var origin = chunk.Coord.ToTileRect();
            foreach (var (index, attribute) in chunk.SortedAttributes)
            {
                var tile = new TilePosition(
                    origin.X + (index % ChunkCoord.SizeInTiles),
                    origin.Y + (index / ChunkCoord.SizeInTiles)
                );
                var at = tile.ToWorld();
                if (attribute.Bridge)
                {
                    yield return Marker(tile, new Rgba(255, 190, 60, 70));
                    yield return Bar(at.X, at.Y, new Rgba(255, 190, 60, 220));
                    yield return Bar(
                        at.X,
                        at.Y + WorldUnits.PerTile - (WorldUnits.PerTile / 8),
                        new Rgba(255, 190, 60, 220)
                    );
                }

                if (attribute.Stairs)
                {
                    for (var step = 0; step < 3; step++)
                    {
                        yield return Bar(
                            at.X,
                            at.Y + (step * WorldUnits.PerTile / 3) + (WorldUnits.PerTile / 12),
                            new Rgba(255, 255, 255, 200)
                        );
                    }
                }
            }
        }

        static DrawQuad Bar(int x, int y, Rgba color) =>
            new(RectF.FromWorld(x, y, WorldUnits.PerTile, WorldUnits.PerTile / 8), color, SceneLayers.Overlays, y + 1);
    }

    private static DrawQuad Marker(TilePosition tile, Rgba color)
    {
        var world = tile.ToWorld();
        return new DrawQuad(
            RectF.FromWorld(world.X, world.Y, WorldUnits.PerTile, WorldUnits.PerTile),
            color,
            SceneLayers.Overlays,
            world.Y
        );
    }

    internal void Invalidate()
    {
        _frame = null;
        FrameInvalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public bool ApplyToolAt(int screenX, int screenY, bool beginStroke) =>
        _editor.ApplyTool(
            Viewport.ScreenToTile(screenX, screenY),
            Viewport.ScreenToWorld(screenX, screenY),
            beginStroke
        );

    /// <summary>Takes over a new snapshot of the draft.</summary>
    internal void Load(ContentSnapshot snapshot, MapId previousMapId, MapDefinition? previousDefinition)
    {
        if (!previousMapId.IsEmpty && previousMapId != _draft.SelectedMapId)
        {
            // A different map can never reuse the previous map's cached chunk lists, even when the
            // content revision did not change.
            _scene.Invalidate(previousMapId);
        }

        TileSize = snapshot.Rules.TileSize;
        Viewport.SetTileSize(TileSize);
        OnPropertyChanged(nameof(TileSize));

        if (
            _scene.Chunks.TileSize != TileSize
            || !ReferenceEquals(_sceneAssets, snapshot.Assets)
            || !ReferenceEquals(previousDefinition, _draft.Map?.Definition)
        )
        {
            // A changed map definition invalidates the chunk cache even when the chunk hashes and the
            // asset catalog are unchanged, because the palette, bounds, or authored collections moved.
            _sceneAssets = snapshot.Assets;
            _scene = new MapCanvasSceneBuilder(_sceneAssets, snapshot.Rules.TileSize);
        }
        else
        {
            _scene.Activate(_draft.Revision);
        }

        if (_draft.Map is not null)
        {
            Viewport.SetBounds(_draft.Map.Definition.Bounds);
        }

        _frame = null;
    }

    /// <summary>Forgets the built frame without asking for a repaint.</summary>
    internal void Forget() => _frame = null;

    /// <summary>Asks the control to repaint what it has.</summary>
    internal void Repaint()
    {
        OnPropertyChanged(nameof(CachedChunkCount));
        FrameInvalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _images?.Dispose();
        _images = null;
        Renderer = null;
    }
}
