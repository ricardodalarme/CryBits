using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Rendering;
using CryBits.Editor.Skia;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Text;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The canvas of the Maps module: camera, cached frame and what is drawn over the tiles.</summary>
public sealed partial class MapCanvasView : ViewModelBase, IMapCanvasSource, IDisposable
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
                OnPropertyChanged(nameof(ZoomText));
            }
        });
        ZoomInCommand = new RelayCommand(() => ZoomAt(Viewport.ViewportWidth / 2, Viewport.ViewportHeight / 2, 1));
        ZoomOutCommand = new RelayCommand(() => ZoomAt(Viewport.ViewportWidth / 2, Viewport.ViewportHeight / 2, -1));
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

    /// <summary>Zooms one step in.</summary>
    public RelayCommand ZoomInCommand { get; }

    /// <summary>Zooms one step out.</summary>
    public RelayCommand ZoomOutCommand { get; }

    /// <summary>The zoom as a percentage of the art size.</summary>
    public string ZoomText => Viewport.IsFitted ? "Fit" : FormattableString.Invariant($"{Viewport.Zoom * 100}%");

    /// <summary>Whether the canvas draws the tile grid.</summary>
    public bool ShowGrid
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Invalidate();
            }
        }
    }

    /// <summary>Whether the canvas marks the blocked tiles with any tool.</summary>
    public bool ShowCollision
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Invalidate();
            }
        }
    }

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
            _frame = _scene.Build(
                _draft.Map,
                _draft.Revision,
                Viewport.Camera,
                Overlay(_draft.Map),
                _editor.Layers.GroundShown,
                _editor.Layers.FringeShown
            );
        }

        return _frame;
    }

    /// <inheritdoc />
    public void SelectTile(int screenX, int screenY) =>
        _editor.Inspector.SelectTile(Viewport.ScreenToTile(screenX, screenY));

    /// <inheritdoc />
    public void PickTile(int screenX, int screenY) => _editor.PickTile(Viewport.ScreenToTile(screenX, screenY));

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
            OnPropertyChanged(nameof(ZoomText));
        }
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
        _editor.Brush.TileSize = TileSize;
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
