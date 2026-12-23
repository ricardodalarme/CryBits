using CryBits.Content.Assets;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Import;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;

namespace CryBits.Editor.Panels.Maps;

/// <summary>An image or sound a map setting can use, or none.</summary>
/// <param name="Id">The asset, or <see langword="null"/> for none.</param>
/// <param name="Label">The file name.</param>
public sealed record MapAssetChoice(AssetId? Id, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

public sealed partial class MapEditorViewModel
{
    private const int LargestSide = 1024;

    private string _newMapName = string.Empty;
    private int _newMapWidth = 40;
    private int _newMapHeight = 30;
    private string _lastImportReport = string.Empty;

    /// <summary>
    /// Makes sure the game has the transparent tile that unpainted cells show, and returns it. The host
    /// sets this; without it a new map starts with no palette.
    /// </summary>
    public Func<AssetId?>? BlankTile { get; set; }

    /// <summary>What to call a file in the pickers.</summary>
    public Func<AssetId, string?>? AssetName { get; set; }

    /// <summary>Creates a map from <see cref="NewMapName"/> and the given size.</summary>
    public RelayCommand NewMapCommand { get; private set; } = null!;

    /// <summary>Removes the open map.</summary>
    public RelayCommand DeleteMapCommand { get; private set; } = null!;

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

    /// <summary>The music files of the game.</summary>
    public IReadOnlyList<MapAssetChoice> MusicChoices { get; private set; } = [];

    /// <summary>The images that can be drawn as fog.</summary>
    public IReadOnlyList<MapAssetChoice> FogChoices { get; private set; } = [];

    /// <summary>Creates a map and opens it.</summary>
    /// <returns><see langword="true"/> when the map was created.</returns>
    public bool CreateMap()
    {
        if (_session is null)
        {
            Status = "Open a project before creating a map.";
            return false;
        }

        if (NewMapName.Trim().Length == 0)
        {
            Status = "Type a name for the new map.";
            return false;
        }

        if (!ValidSize(NewMapWidth, NewMapHeight))
        {
            return false;
        }

        var blank = BlankTile?.Invoke();
        var (name, text) = GameText.Write(_localization, default, NewMapName, "map", "name");
        var id = new MapId(Guid.NewGuid());
        var definition = new MapDefinition
        {
            Id = id,
            Zone = _maps.IsDefaultOrEmpty ? new ZoneId(Guid.NewGuid()) : _maps[0].Definition.Zone,
            Name = name,
            Bounds = new TileRect(0, 0, NewMapWidth, NewMapHeight),
            Environment = MapEnvironment.Default,
            AssetPalette = blank is { } asset ? [asset] : [],
            Revision = 1,
        };

        // Selected first, so the reload the edit causes opens the new map.
        var previous = _selectedMapId;
        _selectedMapId = id;
        if (!ApplySequence([text!, new SetMapEdit(id, definition)]))
        {
            _selectedMapId = previous;
            return false;
        }

        NewMapName = string.Empty;
        Viewport.Fit();
        InvalidateFrame();
        Status = "Map created. Pick a tileset on the left and paint.";
        return true;
    }

    /// <summary>Removes the open map and its tiles.</summary>
    public bool DeleteMap()
    {
        if (_map is not { } map)
        {
            return false;
        }

        return ApplySequence([new SetMapEdit(map.Definition.Id, null)]);
    }

    /// <summary>The readable report of the last Tiled map import, or the empty string.</summary>
    public string LastImportReport
    {
        get => _lastImportReport;
        private set
        {
            if (SetProperty(ref _lastImportReport, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasImportReport));
            }
        }
    }

    /// <summary>Whether a Tiled map import report is available.</summary>
    public bool HasImportReport => _lastImportReport.Length > 0;

    /// <summary>Imports Tiled JSON text as a new map in the open draft and records the report.</summary>
    /// <param name="json">The Tiled map JSON text.</param>
    /// <param name="mapName">The display name of the new map.</param>
    /// <param name="mapId">The identity to use, or <see langword="null"/> to allocate one.</param>
    /// <param name="loadTileset">An optional external tileset loader.</param>
    /// <returns>The prepared outcome, or <see langword="null"/> when the import was rejected.</returns>
    public TiledMapImportOutcome? ImportTiledMap(
        string json,
        string mapName,
        MapId? mapId = null,
        Func<string, string?>? loadTileset = null)
    {
        ArgumentNullException.ThrowIfNull(json);

        if (_session is null || !_session.TryGetDraftSnapshot(out var snapshot))
        {
            Status = "Open a workspace before importing a map.";
            return null;
        }

        var images = _assetImages as EditorAssetImageSource ?? EditorAssetImageSource.Empty;
        var displayName = string.IsNullOrWhiteSpace(mapName) ? "Imported map" : mapName.Trim();
        var (name, text) = GameText.Write(_localization, default, displayName, "map", "name");
        var id = mapId ?? new MapId(Guid.NewGuid());
        var previous = _selectedMapId;
        _selectedMapId = id;
        try
        {
            var outcome = TiledMapImportService.Prepare(
                snapshot,
                images,
                json,
                id,
                name,
                zone: null,
                loadTileset);
            var edits = outcome.Edits;
            if (text is not null)
            {
                edits = edits.Insert(0, text);
            }

            if (!ApplySequence(edits))
            {
                _selectedMapId = previous;
                LastImportReport = string.Empty;
                return null;
            }

            LastImportReport = outcome.Report.Summary;
            Status = outcome.Report.HasSkipped
                ? FormattableString.Invariant(
                    $"Imported Tiled map with {outcome.Report.SkippedCount} skipped item(s).")
                : "Imported Tiled map.";
            return outcome;
        }
        catch (FormatException exception)
        {
            _selectedMapId = previous;
            LastImportReport = string.Empty;
            Status = exception.Message;
            return null;
        }
    }

    /// <summary>Imports a Tiled JSON map file as a new map in the open draft.</summary>
    /// <param name="path">The Tiled map file path.</param>
    /// <param name="mapName">The display name of the new map.</param>
    /// <returns>The prepared outcome, or <see langword="null"/> when the import was rejected.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
    public TiledMapImportOutcome? ImportTiledMapFile(string path, string mapName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            var json = File.ReadAllText(path);
            return ImportTiledMap(
                json,
                mapName,
                loadTileset: TiledImportContext.CreateMapDirectoryLoader(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LastImportReport = string.Empty;
            Status = FormattableString.Invariant($"The Tiled map could not be read: {exception.Message}");
            return null;
        }
    }

    private bool ValidSize(int width, int height)
    {
        if (width is >= 1 and <= LargestSide && height is >= 1 and <= LargestSide)
        {
            return true;
        }

        Status = FormattableString.Invariant($"A map is 1 to {LargestSide} tiles wide and tall.");
        return false;
    }

    private void InitializeMapCommands()
    {
        NewMapCommand = new RelayCommand(() => CreateMap(), () => _session is not null);
        DeleteMapCommand = new RelayCommand(() => DeleteMap(), () => _map is not null);
    }

    /// <summary>Rebuilds the asset choices the map property pickers offer.</summary>
    private void LoadMapChoices(AssetCatalog assets)
    {
        MusicChoices = Choices(assets, static kind => kind == AssetKind.Music);
        FogChoices = Choices(assets, static kind => kind == AssetKind.Texture);
        OnPropertyChanged(nameof(MusicChoices));
        OnPropertyChanged(nameof(FogChoices));
        NewMapCommand.RaiseCanExecuteChanged();
        DeleteMapCommand.RaiseCanExecuteChanged();
    }

    private IReadOnlyList<MapAssetChoice> Choices(AssetCatalog assets, Func<AssetKind, bool> wanted) =>
    [
        new MapAssetChoice(null, "None"),
        .. assets.Items.Where(asset => wanted(asset.Kind)).Select(asset =>
            new MapAssetChoice(asset.Id, AssetName?.Invoke(asset.Id) ?? asset.Id.Value.ToString("D"))),
    ];
}
