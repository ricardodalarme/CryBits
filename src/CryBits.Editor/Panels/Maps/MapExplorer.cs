using System.Collections.ObjectModel;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Maps.Thumbnails;
using CryBits.Editor.Ui.Dialogs;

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
        NewMapCommand = new AsyncRelayCommand(
            RequestNewMapAsync,
            () => _draft.Session is not null,
            exception => _draft.Report(exception.Message)
        );
        DeleteMapCommand = new AsyncRelayCommand(
            RequestDeleteAsync,
            () => _draft.Map is not null,
            exception => _draft.Report(exception.Message)
        );
    }

    private readonly ObservableCollection<string> _mapChoices = [];
    private readonly ObservableCollection<MapExplorerEntry> _allMapEntries = [];
    private readonly ObservableCollection<MapExplorerEntry> _filteredMaps = [];
    private MapExplorerEntry? _selectedMapEntry;
    private HashSet<Guid> _errors = [];
    private string _mapFilter = string.Empty;

    /// <summary>The pictures of the listed maps.</summary>
    public MapThumbnails? Thumbnails { get; internal init; }

    /// <summary>The map names offered where a map is a target, such as a warp.</summary>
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

    /// <summary>Applies <see cref="Filter"/> to the Map Explorer list without changing <see cref="Choices"/>.</summary>
    private void ApplyFilter()
    {
        var filter = _mapFilter.Trim();
        _filteredMaps.Clear();
        foreach (var entry in _allMapEntries)
        {
            if (filter.Length == 0 || entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                _filteredMaps.Add(entry);
            }
        }

        var selected = _filteredMaps.FirstOrDefault(entry => entry.Id == _draft.SelectedMapId);
        if (!ReferenceEquals(_selectedMapEntry, selected))
        {
            _selectedMapEntry = selected;
            OnPropertyChanged(nameof(SelectedEntry));
        }
    }

    /// <summary>
    /// Makes sure the game has the transparent tile that unpainted cells show, and returns it. The host
    /// sets this; without it a new map starts with no palette.
    /// </summary>
    public Func<AssetId?>? BlankTile { get; set; }

    /// <summary>The dialogs of the module, when it has them.</summary>
    internal Func<IEditorDialogs?>? Dialogs { get; set; }

    /// <summary>Asks for a name and size, or takes them from <see cref="NewMapName"/> and the size.</summary>
    public AsyncRelayCommand NewMapCommand { get; }

    /// <summary>Removes the open map.</summary>
    public AsyncRelayCommand DeleteMapCommand { get; }

    /// <summary>The name of the map to create.</summary>
    public string NewMapName
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The width of the map to create, in tiles.</summary>
    public int NewMapWidth
    {
        get;
        set => SetProperty(ref field, value);
    } = 40;

    /// <summary>The height of the map to create, in tiles.</summary>
    public int NewMapHeight
    {
        get;
        set => SetProperty(ref field, value);
    } = 30;

    private async Task RequestNewMapAsync()
    {
        if (Dialogs?.Invoke() is { } dialogs)
        {
            var request = await dialogs
                .ShowAsync(
                    new NewMapDialog
                    {
                        Title = "New map",
                        PrimaryText = "Create",
                        Width = NewMapWidth,
                        Height = NewMapHeight,
                        LargestSide = MapText.LargestSide,
                    }
                )
                .ConfigureAwait(true);
            if (request is null)
            {
                return;
            }

            (NewMapName, NewMapWidth, NewMapHeight) = (request.Name, request.Width, request.Height);
        }

        CreateMap();
    }

    private async Task RequestDeleteAsync()
    {
        if (_draft.Map is { } map && Dialogs?.Invoke() is { } dialogs)
        {
            var usedBy =
                _draft.Session?.TryGetDraftSnapshot(out var content) == true
                    ? DefinitionNames.UsesOfMap(content, map.Definition.Id)
                    : [];
            var question = ChangeListDialog.Delete(_draft.Text(map.Definition.Name), "map", usedBy);
            if (!await dialogs.ShowAsync(question).ConfigureAwait(true))
            {
                return;
            }
        }

        DeleteMap();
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

    internal void ShowErrors(IReadOnlyList<DocumentPath> documents)
    {
        var errors = documents
            .Where(static path => path.Kind is DocumentKind.Map or DocumentKind.MapChunk)
            .Select(static path => path.Id)
            .ToHashSet();
        if (!errors.SetEquals(_errors))
        {
            _errors = errors;
            Rebuild();
        }
    }

    internal void Rebuild()
    {
        var dirty = (_draft.Session?.DirtyDocuments ?? [])
            .Where(static path => path.Kind is DocumentKind.Map or DocumentKind.MapChunk)
            .Select(static path => path.Id)
            .ToHashSet();
        string[] names = [.. _draft.Maps.Select(map => _draft.Text(map.Definition.Name))];
        _allMapEntries.Clear();
        foreach (var (map, name) in _draft.Maps.Zip(names))
        {
            var id = map.Definition.Id.Value;
            _allMapEntries.Add(
                new MapExplorerEntry(map.Definition.Id, name, dirty.Contains(id), _errors.Contains(id), map, Thumbnails)
            );
        }

        if (!names.SequenceEqual(_mapChoices, StringComparer.Ordinal))
        {
            _mapChoices.Clear();
            foreach (var name in names)
            {
                _mapChoices.Add(name);
            }
        }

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
        _errors = [];
        _allMapEntries.Clear();
        _filteredMaps.Clear();
        _selectedMapEntry = null;
        _mapFilter = string.Empty;
        OnPropertyChanged(nameof(Filter));
        OnPropertyChanged(nameof(SelectedEntry));
    }
}
