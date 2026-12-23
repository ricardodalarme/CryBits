using CryBits.Content.Assets;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Text;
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

    /// <summary>The sounds a map can play.</summary>
    public IReadOnlyList<MapAssetChoice> SoundChoices { get; private set; } = [];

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
        SoundChoices = Choices(assets, static kind => kind is AssetKind.Sound or AssetKind.Music);
        FogChoices = Choices(assets, static kind => kind == AssetKind.Texture);
        OnPropertyChanged(nameof(MusicChoices));
        OnPropertyChanged(nameof(SoundChoices));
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
