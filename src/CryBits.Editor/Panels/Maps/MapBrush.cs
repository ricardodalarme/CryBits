using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.Rendering;
using CryBits.Editor.ViewModels;
using CryBits.Rendering.Assets;
using System.Collections.ObjectModel;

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
    private int _paintSourceX;
    private int _paintSourceY;
    private TileFlags _paintFlags;

    /// <summary>The map palette entries, in index order.</summary>
    public IReadOnlyList<MapPaletteEntry> Entries => _palette;

    /// <summary>The selected palette index.</summary>
    public int SelectedIndex
    {
        get => _selectedPaletteIndex;
        set
        {
            if (SetProperty(ref _selectedPaletteIndex, Math.Clamp(value, 0, Math.Max(0, _palette.Count - 1))))
            {
                Picked?.Invoke();
                OnPropertyChanged(nameof(Image));
            }
        }
    }

    /// <summary>The image file the tile picker shows, or <see langword="null"/>.</summary>
    public string? Image =>
        Entry is { } entry && _assetImages is EditorAssetImageSource images
            ? images.FileOf(entry.Asset)
            : null;

    /// <summary>The selected palette entry, or <see langword="null"/> when there is nothing to paint with.</summary>
    public MapPaletteEntry? Entry
    {
        get
        {
            if (_selectedPaletteIndex < 0 || _selectedPaletteIndex >= _palette.Count)
            {
                return null;
            }

            MapPaletteEntry entry = _palette[_selectedPaletteIndex];
            return entry.Autotile is not null
                ? entry.WithCell(SourceX, SourceY, TileFlags.Autotile)
                : entry.WithCell(SourceX, SourceY, Flags);
        }
    }

    /// <summary>The source X cell the paint tool writes inside the selected palette asset.</summary>
    public int SourceX
    {
        get => _paintSourceX;
        set
        {
            if (SetProperty(ref _paintSourceX, Math.Clamp(value, 0, ushort.MaxValue)))
            {
                OnPropertyChanged(nameof(Entry));
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>The source Y cell the paint tool writes inside the selected palette asset.</summary>
    public int SourceY
    {
        get => _paintSourceY;
        set
        {
            if (SetProperty(ref _paintSourceY, Math.Clamp(value, 0, ushort.MaxValue)))
            {
                OnPropertyChanged(nameof(Entry));
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>The flags the paint tool writes on the tile.</summary>
    public TileFlags Flags
    {
        get => _paintFlags;
        set
        {
            if (SetProperty(ref _paintFlags, value))
            {
                OnPropertyChanged(nameof(Entry));
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(FlagsIndex));
            }
        }
    }

    /// <summary>The paint flag choices the picker shows.</summary>
    public static IReadOnlyList<TileFlags> FlagChoices { get; } =
    [
        TileFlags.None,
        TileFlags.FlipX,
        TileFlags.FlipY,
        TileFlags.Rotate90,
        TileFlags.Autotile,
        TileFlags.Animated,
    ];

    /// <summary>The paint flag choices exposed to the view.</summary>
    public IReadOnlyList<TileFlags> FlagOptions => FlagChoices;

    /// <summary>The selected paint flag index.</summary>
    public int FlagsIndex
    {
        get => Math.Max(0, MapText.IndexOfChoice(FlagChoices, Flags));
        set => Flags = FlagChoices[Math.Clamp(value, 0, FlagChoices.Count - 1)];
    }

    /// <summary>A readable active palette summary.</summary>
    public string Summary => Entry is { } entry
        ? entry.Autotile is { } autotile
            ? FormattableString.Invariant($"{entry.DisplayText} · {autotile.Tiles.Length} tiles")
            : FormattableString.Invariant(
                $"{entry.DisplayText} · cell {SourceX},{SourceY} · {Flags}")
        : "No palette entry";

    /// <summary>
    /// What can be painted: the images this map already uses, then every other tileset of the game.
    /// </summary>
    internal void Rebuild()
    {
        MapPaletteEntry? selectedEntry = Entry;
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
                    _palette.Add(new MapPaletteEntry(index, tileset.Texture, descriptor)
                    {
                        Name = GameText.Read(_draft.Localization, tileset.Name),
                        Tileset = tileset,
                        Autotile = autotile,
                    });
                }
            }
        }

        var kept = -1;
        if (selectedAutotile is not null)
        {
            for (var i = 0; i < _palette.Count; i++)
            {
                if (_palette[i].Asset == selected &&
                    _palette[i].Autotile is { } candidate &&
                    candidate.Name == selectedAutotile.Name &&
                    _palette[i].Tileset?.Id == selectedTileset?.Id)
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

        _selectedPaletteIndex = kept >= 0 ? kept : Math.Clamp(_selectedPaletteIndex, 0, Math.Max(0, _palette.Count - 1));
        OnPropertyChanged(nameof(SelectedIndex));
        OnPropertyChanged(nameof(Image));
        OnPropertyChanged(nameof(Entry));
        OnPropertyChanged(nameof(Summary));

        void AddEntry(int index, AssetId asset)
        {
            _draft.Assets.TryGet(asset, out var descriptor);
            var tileset = _draft.Definitions.Tilesets.Items.FirstOrDefault(candidate => candidate.Texture == asset);
            _palette.Add(new MapPaletteEntry(index, asset, descriptor)
            {
                Name = tileset is null ? null : GameText.Read(_draft.Localization, tileset.Name),
            });
        }
    }

    internal void Clear() => _palette.Clear();
}
