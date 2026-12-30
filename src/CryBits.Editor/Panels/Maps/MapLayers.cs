using CryBits.Content.Pipeline.Workspace.Documents;

namespace CryBits.Editor.Panels.Maps;

/// <summary>One tile layer in the list.</summary>
public sealed class MapLayerRow : ViewModelBase
{
    private readonly Action _changed;

    internal MapLayerRow(MapTileLayer layer, string hint, Action changed)
    {
        Layer = layer;
        Hint = hint;
        _changed = changed;
    }

    /// <summary>The layer.</summary>
    public MapTileLayer Layer { get; }

    /// <summary>The layer name.</summary>
    public string Name => Layer.ToString();

    /// <summary>Where the layer is drawn.</summary>
    public string Hint { get; }

    /// <summary>The automation name of the eye button.</summary>
    public string ToggleName => FormattableString.Invariant($"Show {Name} layer");

    /// <summary>Whether the canvas draws the layer.</summary>
    public bool IsShown
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                _changed();
            }
        }
    } = true;

    /// <summary>The layer name, which is how an agent chooses the row.</summary>
    public override string ToString() => Name;
}

/// <summary>The tile layers, listed from the top one down.</summary>
public sealed class MapLayers : ViewModelBase
{
    private readonly MapEditorViewModel _editor;
    private readonly MapLayerRow _ground;
    private readonly MapLayerRow _fringe;

    internal MapLayers(MapEditorViewModel editor, Action shownChanged)
    {
        _editor = editor;
        _fringe = new MapLayerRow(MapTileLayer.Fringe, "above player", shownChanged);
        _ground = new MapLayerRow(MapTileLayer.Ground, "tiles", shownChanged);
        Rows = [_fringe, _ground];
    }

    /// <summary>The layers.</summary>
    public IReadOnlyList<MapLayerRow> Rows { get; }

    /// <summary>The layer that is painted on.</summary>
    public MapLayerRow? Selected
    {
        get => _editor.ActiveLayer == MapTileLayer.Ground ? _ground : _fringe;
        set
        {
            if (value is not null)
            {
                _editor.ActiveLayer = value.Layer;
            }
        }
    }

    internal bool GroundShown => _ground.IsShown;

    internal bool FringeShown => _fringe.IsShown;

    internal void Refresh() => OnPropertyChanged(nameof(Selected));
}
