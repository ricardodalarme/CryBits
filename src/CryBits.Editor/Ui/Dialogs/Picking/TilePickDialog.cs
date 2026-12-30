using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Rendering;
using CryBits.Editor.Skia;
using CryBits.Rendering.Assets;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Text;

namespace CryBits.Editor.Ui.Dialogs.Picking;

/// <summary>A map to click a cell on, with the cell also typeable.</summary>
public sealed class TilePickDialog : EditorDialog<TileChoice?>, IMapCanvasSource, IDisposable
{
    private readonly ContentSnapshot _content;
    private readonly ImmutableArray<MapContent> _maps;
    private readonly SkiaImageCache _images;
    private MapCanvasSceneBuilder _scene;
    private MapCanvasFrame? _frame;
    private bool _fit = true;
    private int _index;

    internal TilePickDialog(IAssetImageSource images, ContentSnapshot content, MapId map, TilePosition tile)
    {
        _content = content;
        _maps = [.. content.Maps.Items];
        MapNames = [.. _maps.Select(candidate => content.Localization.Get(candidate.Definition.Name))];
        _index = Math.Max(0, IndexOf(map));
        _images = new SkiaImageCache(images, new SkiaImageFactory());
        Renderer = new SkiaMapRenderer(_images, FontAtlasCatalog.Empty);
        _scene = new MapCanvasSceneBuilder(content.Assets, content.Rules.TileSize);
        Viewport = new MapViewport(800, 600, TileRect.Zero);
        Viewport.SetTileSize(content.Rules.TileSize);
        Viewport.SetBounds(Map.Definition.Bounds);
        Tile = Map.Definition.Contains(tile) ? tile : Origin;
    }

    /// <inheritdoc />
    public event EventHandler? FrameInvalidated;

    /// <inheritdoc />
    public SkiaMapRenderer Renderer { get; }

    /// <summary>The zoom and pan of the shown map.</summary>
    public MapViewport Viewport { get; }

    /// <summary>The maps to choose from.</summary>
    public IReadOnlyList<string> MapNames { get; }

    /// <summary>The shown map.</summary>
    public int MapIndex
    {
        get => _index;
        set
        {
            if (value < 0 || value >= _maps.Length || value == _index)
            {
                return;
            }

            _index = value;
            _scene = new MapCanvasSceneBuilder(_content.Assets, _content.Rules.TileSize);
            Viewport.SetBounds(Map.Definition.Bounds);
            _fit = true;
            if (!Map.Definition.Contains(Tile))
            {
                Tile = Origin;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(CanAccept));
            Invalidate();
        }
    }

    /// <summary>The chosen cell.</summary>
    public TilePosition Tile
    {
        get;
        private set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged(nameof(X));
                OnPropertyChanged(nameof(Y));
                OnPropertyChanged(nameof(CanAccept));
                Invalidate();
            }
        }
    }

    /// <summary>The column of the chosen cell.</summary>
    public int X
    {
        get => Tile.X;
        set => Tile = new TilePosition(value, Tile.Y);
    }

    /// <summary>The row of the chosen cell.</summary>
    public int Y
    {
        get => Tile.Y;
        set => Tile = new TilePosition(Tile.X, value);
    }

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => Map.Definition.Contains(Tile);

    /// <inheritdoc />
    public override TileChoice? Cancelled => null;

    /// <inheritdoc />
    public override TileChoice? Accepted => CanAccept ? new TileChoice(Map.Definition.Id, Tile) : null;

    private MapContent Map => _maps[_index];

    private TilePosition Origin => new(Map.Definition.Bounds.X, Map.Definition.Bounds.Y);

    /// <inheritdoc />
    public MapCanvasFrame? BuildFrame(int width, int height)
    {
        Viewport.Resize(width, height);
        if (_fit)
        {
            _fit = false;
            Viewport.Fit();
        }

        if (_frame is null || _frame.Camera != Viewport.Camera)
        {
            _frame = _scene.Build(Map, _content.Revision, Viewport.Camera, Highlight(), true, true);
        }

        return _frame;
    }

    /// <inheritdoc />
    public void SelectTile(int screenX, int screenY)
    {
        var tile = Viewport.ScreenToTile(screenX, screenY);
        if (Map.Definition.Contains(tile))
        {
            Tile = tile;
        }
    }

    /// <inheritdoc />
    public bool ApplyToolAt(int screenX, int screenY, bool beginStroke)
    {
        SelectTile(screenX, screenY);
        return false;
    }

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

    /// <inheritdoc />
    public void Dispose() => _images.Dispose();

    private int IndexOf(MapId id)
    {
        for (var index = 0; index < _maps.Length; index++)
        {
            if (_maps[index].Definition.Id == id)
            {
                return index;
            }
        }

        return -1;
    }

    private IEnumerable<DrawCommand> Highlight()
    {
        var world = Tile.ToWorld();
        yield return new DrawQuad(
            RectF.FromWorld(world.X, world.Y, WorldUnits.PerTile, WorldUnits.PerTile),
            new Rgba(255, 220, 40, 150),
            SceneLayers.Overlays,
            world.Y
        );
    }

    private void Invalidate()
    {
        _frame = null;
        FrameInvalidated?.Invoke(this, EventArgs.Empty);
    }
}
