using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Rendering;
using CryBits.Rendering.Assets;

namespace CryBits.Editor.Panels.Maps;

/// <summary>What the paint tool paints with: the palette entry, the cell inside it and the flags.</summary>
public sealed class MapBrush : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly IAssetImageSource _assetImages;

    internal MapBrush(MapDraft draft, IAssetImageSource assetImages)
    {
        _draft = draft;
        _assetImages = assetImages;
    }

    /// <summary>Raised when another palette entry was picked.</summary>
    internal event Action? Picked;

    private readonly ObservableCollection<MapPaletteEntry> _palette = [];
    private int _selectedPaletteIndex;

    /// <summary>The map palette entries, in index order.</summary>
    public IReadOnlyList<MapPaletteEntry> Entries => _palette;

    /// <summary>The selected palette index.</summary>
    public int SelectedIndex
    {
        get => _selectedPaletteIndex;
        set
        {
            // A combo box writes -1 back while its entries are replaced.
            if (value < 0)
            {
                return;
            }

            if (SetProperty(ref _selectedPaletteIndex, Math.Clamp(value, 0, Math.Max(0, _palette.Count - 1))))
            {
                Picked?.Invoke();
                (StampWidth, StampHeight) = (1, 1);
                OnPropertyChanged(nameof(Image));
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(Preview));
                OnPropertyChanged(nameof(AutotileName));
            }
        }
    }

    /// <summary>The image file the tile picker shows, or <see langword="null"/>.</summary>
    public string? Image =>
        Entry is { } entry && _assetImages is EditorAssetImageSource images ? images.FileOf(entry.Asset) : null;

    /// <summary>The selected palette entry, or <see langword="null"/> when there is nothing to paint with.</summary>
    public MapPaletteEntry? Entry
    {
        get
        {
            if (_selectedPaletteIndex < 0 || _selectedPaletteIndex >= _palette.Count)
            {
                return null;
            }

            var entry = _palette[_selectedPaletteIndex];
            return entry.Autotile is not null
                ? entry.WithCell(SourceX, SourceY, TileFlags.Autotile)
                : entry.WithCell(SourceX, SourceY, Flags);
        }
    }

    /// <summary>The source X cell the paint tool writes inside the selected palette asset.</summary>
    public int SourceX
    {
        get;
        set
        {
            if (SetProperty(ref field, Math.Clamp(value, 0, ushort.MaxValue)))
            {
                OnPropertyChanged(nameof(Entry));
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(Preview));
            }
        }
    }

    /// <summary>The source Y cell the paint tool writes inside the selected palette asset.</summary>
    public int SourceY
    {
        get;
        set
        {
            if (SetProperty(ref field, Math.Clamp(value, 0, ushort.MaxValue)))
            {
                OnPropertyChanged(nameof(Entry));
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(Preview));
            }
        }
    }

    /// <summary>The widest brush, in stamps.</summary>
    public const int LargestSize = 16;

    /// <summary>How many times the stamp repeats along each side of what one click paints.</summary>
    public int Size
    {
        get;
        set
        {
            if (SetProperty(ref field, Math.Clamp(value, 1, LargestSize)))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    } = 1;

    /// <summary>How many sheet cells wide the stamp is.</summary>
    public int StampWidth
    {
        get;
        set
        {
            if (SetProperty(ref field, Math.Max(1, value)))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    } = 1;

    /// <summary>How many sheet cells tall the stamp is.</summary>
    public int StampHeight
    {
        get;
        set
        {
            if (SetProperty(ref field, Math.Max(1, value)))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    } = 1;

    /// <summary>The flags the paint tool writes on the tile.</summary>
    public TileFlags Flags
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(Entry));
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(FlagsIndex));
            }
        }
    }

    /// <summary>The paint flag choices the picker shows.</summary>
    public static IReadOnlyList<TileFlags> FlagChoices { get; } =
    [TileFlags.None, TileFlags.FlipX, TileFlags.FlipY, TileFlags.Rotate90, TileFlags.Autotile, TileFlags.Animated];

    /// <summary>The paint flag choices exposed to the view.</summary>
    public IReadOnlyList<TileFlags> FlagOptions => FlagChoices;

    /// <summary>The selected paint flag index.</summary>
    public int FlagsIndex
    {
        get => Math.Max(0, MapText.IndexOfChoice(FlagChoices, Flags));
        set => Flags = FlagChoices[Math.Clamp(value, 0, FlagChoices.Count - 1)];
    }

    /// <summary>The autotile the brush paints with, or that it is off.</summary>
    public string AutotileName => Entry?.Autotile?.Name ?? "Off";

    /// <summary>The picture of the tile the brush paints, or <see langword="null"/>.</summary>
    public IImage? Preview
    {
        get
        {
            var sheet = Sheet(Image);
            var area = new PixelRect(SourceX, SourceY, TileSize, TileSize);
            return sheet is not null && new PixelRect(sheet.PixelSize).Contains(area)
                ? new CroppedBitmap(sheet, area)
                : null;
        }
    }

    internal int TileSize { get; set; } = MapViewport.TilePixels;

    // A sheet lives until the brush is cleared: the inspector may still show a crop of an earlier one.
    private readonly Dictionary<string, Bitmap> _sheets = [];

    private Bitmap? Sheet(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        if (!_sheets.TryGetValue(path, out var sheet))
        {
            _sheets[path] = sheet = new Bitmap(path);
        }

        return sheet;
    }

    /// <summary>Takes a painted tile as the brush.</summary>
    /// <returns><see langword="false"/> when the palette offers no image for it.</returns>
    internal bool Pick(ImmutableArray<AssetId> palette, MapTile tile)
    {
        if (tile.AssetIndex >= palette.Length)
        {
            return false;
        }

        var asset = palette[tile.AssetIndex];
        var autotiled = (tile.Flags & TileFlags.Autotile) != 0;
        for (var index = 0; index < _palette.Count; index++)
        {
            var entry = _palette[index];
            if (entry.Asset == asset && (autotiled ? Draws(entry, tile) : entry.Autotile is null))
            {
                SelectedIndex = index;
                (SourceX, SourceY) = (tile.SourceX, tile.SourceY);
                (StampWidth, StampHeight) = (1, 1);
                Flags = tile.Flags & ~TileFlags.Autotile;
                return true;
            }
        }

        return false;
    }

    private static bool Draws(MapPaletteEntry entry, MapTile tile) =>
        entry is { Tileset: { } tileset, Autotile: { } autotile }
        && tileset.Tiles.Any(cell =>
            cell.SourceX == tile.SourceX && cell.SourceY == tile.SourceY && autotile.Tiles.Contains(cell.Index)
        );

    /// <summary>A readable active palette summary.</summary>
    public string Summary =>
        Entry is { } entry
            ? entry.Autotile is { } autotile
                ? FormattableString.Invariant($"{entry.DisplayText} · {autotile.Tiles.Length} tiles")
                : FormattableString.Invariant(
                    $"{entry.DisplayText} · cell {SourceX / TileSize},{SourceY / TileSize} · {StampWidth}x{StampHeight} · size {Size} · {Flags}"
                )
            : "No palette entry";

    /// <summary>
    /// What can be painted: the images this map already uses, then every other tileset of the game.
    /// </summary>
    internal void Rebuild()
    {
        var selectedEntry = Entry;
        var selected = selectedEntry?.Asset;
        var selectedAutotile = selectedEntry?.Autotile;
        var selectedTileset = selectedEntry?.Tileset;
        _palette.Clear();
        if (_draft.Map is { } map)
        {
            var palette = map.Definition.AssetPalette;
            for (var index = 0; index < palette.Length; index++)
            {
                if (!palette[index].IsEmpty && palette[index] != BlankTileAsset.Id)
                {
                    AddEntry(index, palette[index]);
                }
            }

            foreach (var tileset in _draft.Definitions.Tilesets.Items)
            {
                if (!palette.Contains(tileset.Texture) && _palette.All(entry => entry.Asset != tileset.Texture))
                {
                    AddEntry(-1, tileset.Texture);
                }

                foreach (var autotile in tileset.Autotiles)
                {
                    var index = -1;
                    for (var i = 0; i < palette.Length; i++)
                    {
                        if (palette[i] == tileset.Texture)
                        {
                            index = i;
                            break;
                        }
                    }

                    _draft.Assets.TryGet(tileset.Texture, out var descriptor);
                    _palette.Add(
                        new MapPaletteEntry(index, tileset.Texture, descriptor)
                        {
                            Name = GameText.Read(_draft.Localization, tileset.Name),
                            Tileset = tileset,
                            Autotile = autotile,
                        }
                    );
                }
            }
        }

        var kept = -1;
        if (selectedAutotile is not null)
        {
            for (var i = 0; i < _palette.Count; i++)
            {
                if (
                    _palette[i].Asset == selected
                    && _palette[i].Autotile is { } candidate
                    && candidate.Name == selectedAutotile.Name
                    && _palette[i].Tileset?.Id == selectedTileset?.Id
                )
                {
                    kept = i;
                    break;
                }
            }
        }
        else if (selected is { } asset)
        {
            for (var i = 0; i < _palette.Count; i++)
            {
                if (_palette[i].Asset == asset && _palette[i].Autotile is null)
                {
                    kept = i;
                    break;
                }
            }
        }

        var chosen = kept >= 0 ? kept : Math.Clamp(_selectedPaletteIndex, 0, Math.Max(0, _palette.Count - 1));

        // The picker lost its choice with the old entries and takes it again only when the value changes.
        _selectedPaletteIndex = -1;
        OnPropertyChanged(nameof(SelectedIndex));
        _selectedPaletteIndex = chosen;
        OnPropertyChanged(nameof(SelectedIndex));
        OnPropertyChanged(nameof(Image));
        OnPropertyChanged(nameof(Entry));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(AutotileName));

        void AddEntry(int index, AssetId asset)
        {
            _draft.Assets.TryGet(asset, out var descriptor);
            var tileset = _draft.Definitions.Tilesets.Items.FirstOrDefault(candidate => candidate.Texture == asset);
            _palette.Add(
                new MapPaletteEntry(index, asset, descriptor)
                {
                    Name = tileset is null ? null : GameText.Read(_draft.Localization, tileset.Name),
                }
            );
        }
    }

    internal void Clear()
    {
        _palette.Clear();
        OnPropertyChanged(nameof(Preview));
        foreach (var sheet in _sheets.Values)
        {
            sheet.Dispose();
        }

        _sheets.Clear();
    }
}
