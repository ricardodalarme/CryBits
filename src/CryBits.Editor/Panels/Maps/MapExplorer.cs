using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.ViewModels;
using System.Collections.ObjectModel;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The maps of the game: picking one, filtering them, creating and removing them.</summary>
public sealed class MapExplorer : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly MapCanvasView _canvas;

    internal MapExplorer(MapDraft draft, MapCanvasView canvas)
    {
        _draft = draft;
        _canvas = canvas;
        NewMapCommand = new RelayCommand(() => CreateMap(), () => _draft.Session is not null);
        DeleteMapCommand = new RelayCommand(() => DeleteMap(), () => _draft.Map is not null);
    }

    private readonly ObservableCollection<string> _mapChoices = [];
    private readonly ObservableCollection<MapExplorerEntry> _allMapEntries = [];
    private readonly ObservableCollection<MapExplorerEntry> _filteredMaps = [];
    private MapExplorerEntry? _selectedMapEntry;
    private string _mapFilter = string.Empty;
    private bool _replacingChoices;

    /// <summary>The map picker labels.</summary>
    public IReadOnlyList<string> Choices => _mapChoices;

    /// <summary>The maps the Map Explorer shows after applying <see cref="Filter"/>.</summary>
    public IReadOnlyList<MapExplorerEntry> FilteredMaps => _filteredMaps;

    /// <summary>The Map Explorer filter text; empty shows every map.</summary>
    public string Filter
    {
        get => _mapFilter;
        set
        {
            if (SetProperty(ref _mapFilter, value ?? string.Empty))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>The map selected in the Map Explorer list, or <see langword="null"/> when filtered out.</summary>
    public MapExplorerEntry? SelectedEntry
    {
        get => _selectedMapEntry;
        set
        {
            if (value is null)
            {
                SetProperty(ref _selectedMapEntry, null);
                return;
            }

            if (value.Id == _draft.SelectedMapId)
            {
                SetProperty(ref _selectedMapEntry, value);
                return;
            }

            _selectedMapEntry = value;
            OnPropertyChanged(nameof(SelectedEntry));
            _draft.SelectMap(value.Id);
        }
    }

    /// <summary>The selected map index.</summary>
    public int SelectedIndex
    {
        get => _replacingChoices ? -1 : _draft.IndexOfMap(_draft.SelectedMapId);
        set
        {
            if (value < 0 || value >= _draft.MapIds.Length || value == _draft.IndexOfMap(_draft.SelectedMapId))
            {
                return;
            }

            _draft.SelectMap(_draft.MapIds[value]);
        }
    }

    /// <summary>Applies <see cref="Filter"/> to the Map Explorer list without changing the map picker.</summary>
    private void ApplyFilter()
    {
        var filter = _mapFilter.Trim();
        _filteredMaps.Clear();
        foreach (MapExplorerEntry entry in _allMapEntries)
        {
            if (filter.Length == 0 || entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                _filteredMaps.Add(entry);
            }
        }

        MapExplorerEntry? selected = _filteredMaps.FirstOrDefault(entry => entry.Id == _draft.SelectedMapId);
        if (!ReferenceEquals(_selectedMapEntry, selected))
        {
            _selectedMapEntry = selected;
            OnPropertyChanged(nameof(SelectedEntry));
        }
    }

    private string _newMapName = string.Empty;
    private int _newMapWidth = 40;
    private int _newMapHeight = 30;

    /// <summary>
    /// Makes sure the game has the transparent tile that unpainted cells show, and returns it. The host
    /// sets this; without it a new map starts with no palette.
    /// </summary>
    public Func<AssetId?>? BlankTile { get; set; }

    /// <summary>Creates a map from <see cref="NewMapName"/> and the given size.</summary>
    public RelayCommand NewMapCommand { get; }

    /// <summary>Removes the open map.</summary>
    public RelayCommand DeleteMapCommand { get; }

    /// <summary>The name of the map to create.</summary>
    public string NewMapName
    {
        get => _newMapName;
        set => SetProperty(ref _newMapName, value ?? string.Empty);
    }

    /// <summary>The width of the map to create, in tiles.</summary>
    public int NewMapWidth
    {
        get => _newMapWidth;
        set => SetProperty(ref _newMapWidth, value);
    }

    /// <summary>The height of the map to create, in tiles.</summary>
    public int NewMapHeight
    {
        get => _newMapHeight;
        set => SetProperty(ref _newMapHeight, value);
    }

    /// <summary>Creates a map and opens it.</summary>
    /// <returns><see langword="true"/> when the map was created.</returns>
    public bool CreateMap()
    {
        if (_draft.Session is null)
        {
            _draft.Report("Open a project before creating a map.");
            return false;
        }

        if (NewMapName.Trim().Length == 0)
        {
            _draft.Report("Type a name for the new map.");
            return false;
        }

        if (!ValidSize(NewMapWidth, NewMapHeight))
        {
            return false;
        }

        var blank = BlankTile?.Invoke();
        var (name, text) = GameText.Write(_draft.Localization, default, NewMapName, "map", "name");
        var id = new MapId(Guid.NewGuid());
        var definition = new MapDefinition
        {
            Id = id,
            Zone = _draft.Maps.IsDefaultOrEmpty ? new ZoneId(Guid.NewGuid()) : _draft.Maps[0].Definition.Zone,
            Name = name,
            Bounds = new TileRect(0, 0, NewMapWidth, NewMapHeight),
            Environment = MapEnvironment.Default,
            AssetPalette = blank is { } asset ? [asset] : [],
            Revision = 1,
        };

        // Selected first, so the reload the edit causes opens the new map.
        var previous = _draft.SelectedMapId;
        _draft.SelectedMapId = id;
        if (!_draft.ApplySequence([text!, new SetMapEdit(id, definition)]))
        {
            _draft.SelectedMapId = previous;
            return false;
        }

        NewMapName = string.Empty;
        _canvas.Viewport.Fit();
        _canvas.Invalidate();
        _draft.Report("Map created. Pick a tileset on the left and paint.");
        return true;
    }

    /// <summary>Removes the open map and its tiles.</summary>
    public bool DeleteMap()
    {
        if (_draft.Map is not { } map)
        {
            return false;
        }

        return _draft.ApplySequence([new SetMapEdit(map.Definition.Id, null)]);
    }

    private bool ValidSize(int width, int height)
    {
        if (width is >= 1 and <= MapText.LargestSide && height is >= 1 and <= MapText.LargestSide)
        {
            return true;
        }

        _draft.Report(FormattableString.Invariant($"A map is 1 to {MapText.LargestSide} tiles wide and tall."));
        return false;
    }

    internal void Rebuild()
    {
        string[] names = [.. _draft.Maps.Select(map => _draft.Text(map.Definition.Name))];
        _allMapEntries.Clear();
        foreach (var (map, name) in _draft.Maps.Zip(names))
        {
            _allMapEntries.Add(new MapExplorerEntry(map.Definition.Id, name));
        }

        if (!names.SequenceEqual(_mapChoices, StringComparer.Ordinal))
        {
            // The picker drops its selection with its items, but the binding only pushes an index
            // that differs from the last one it read, so it is shown "none" first.
            _replacingChoices = true;
            _mapChoices.Clear();
            foreach (var name in names)
            {
                _mapChoices.Add(name);
            }

            OnPropertyChanged(nameof(SelectedIndex));
            _replacingChoices = false;
        }

        OnPropertyChanged(nameof(SelectedIndex));
        ApplyFilter();
    }

    internal void RefreshCommands()
    {
        NewMapCommand.RaiseCanExecuteChanged();
        DeleteMapCommand.RaiseCanExecuteChanged();
    }

    internal void Clear()
    {
        _mapChoices.Clear();
        _allMapEntries.Clear();
        _filteredMaps.Clear();
        _selectedMapEntry = null;
        _mapFilter = string.Empty;
        OnPropertyChanged(nameof(Filter));
        OnPropertyChanged(nameof(SelectedEntry));
    }
}
