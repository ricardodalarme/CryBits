using System.Collections.Immutable;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>Making, renaming and filling the autotiles of the selected tileset.</summary>
public sealed class AutotileEditor : ViewModelBase
{
    private readonly TilesetEditorViewModel _module;
    private Guid _tileset;

    internal AutotileEditor(TilesetEditorViewModel module)
    {
        _module = module;
        AddCommand = new RelayCommand(Add, () => Tileset is { Tiles.Length: > 0 });
        RenameCommand = new RelayCommand(Rename, () => Current is not null);
        DeleteCommand = new RelayCommand(Delete, () => Current is not null);
    }

    /// <summary>The layouts a new autotile can have, in the order of <see cref="NewLayout"/>.</summary>
    public IReadOnlyList<string> Layouts { get; } = ["16 tiles", "47 tiles (blob)"];

    /// <summary>The layout of the next new autotile.</summary>
    public int NewLayout
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, 0, 1));
    }

    /// <summary>Adds an autotile filled with the picked tile.</summary>
    public RelayCommand AddCommand { get; }

    /// <summary>Gives the selected autotile the name in <see cref="Name"/>.</summary>
    public RelayCommand RenameCommand { get; }

    /// <summary>Removes the selected autotile.</summary>
    public RelayCommand DeleteCommand { get; }

    /// <summary>The selected autotile, or -1.</summary>
    public int SelectedIndex
    {
        get;
        set
        {
            // The list reports -1 while its rows are replaced.
            if (value >= 0 && SetProperty(ref field, value))
            {
                SelectedSlot = 0;
                Refresh();
            }
        }
    }

    /// <summary>The name of the selected autotile, or the one to give it.</summary>
    public string Name
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Whether an autotile is selected.</summary>
    public bool HasSelection => Current is not null;

    /// <summary>The patterns of the selected autotile.</summary>
    public IReadOnlyList<AutotileSlot> Slots { get; private set; } = [];

    /// <summary>A sample shape drawn with the selected autotile, row by row.</summary>
    public IReadOnlyList<IImage?> Preview { get; private set; } = [];

    /// <summary>How many sample cells make a row.</summary>
    public static int PreviewColumns => AutotileSample.Width;

    /// <summary>The slot the next atlas click fills.</summary>
    public int SelectedSlot
    {
        get;
        private set => SetProperty(ref field, value);
    }

    private TilesetDefinition? Tileset => _module.SelectedDefinition;

    private AutotileDefinition? Current =>
        Tileset is { } tileset && SelectedIndex >= 0 && SelectedIndex < tileset.Autotiles.Length
            ? tileset.Autotiles[SelectedIndex]
            : null;

    /// <summary>Puts a tile in the selected slot and moves to the next one.</summary>
    public void Assign(int tile)
    {
        if (Current is not { } autotile || SelectedSlot >= autotile.Tiles.Length)
        {
            return;
        }

        var slot = SelectedSlot;
        if (autotile.Tiles[slot] != tile)
        {
            Replace(SelectedIndex, autotile with { Tiles = autotile.Tiles.SetItem(slot, tile) }, "Set the pattern.");
        }

        Select(Math.Min(slot + 1, autotile.Tiles.Length - 1));
    }

    /// <summary>Takes over the autotiles of the selected tileset.</summary>
    internal void Load()
    {
        var id = Tileset?.Id.Value ?? Guid.Empty;
        if (id != _tileset)
        {
            _tileset = id;
            SelectedIndex = 0;
            SelectedSlot = 0;
        }

        var count = Tileset?.Autotiles.Length ?? 0;
        if (SelectedIndex >= count && count > 0)
        {
            SelectedIndex = count - 1;
        }

        Refresh();
    }

    private void Refresh()
    {
        var autotile = Current;
        Name = autotile?.Name ?? string.Empty;
        var pictures = new Dictionary<int, IImage?>();
        IImage? PictureOf(int tile) => pictures.TryGetValue(tile, out var found) ? found : pictures[tile] = Crop(tile);

        Slots = autotile is null
            ? []
            :
            [
                .. autotile.Tiles.Select(
                    (tile, index) =>
                        new AutotileSlot(index, AutotileSample.MaskOf(autotile.Layout, index), PictureOf(tile), Select)
                        {
                            IsSelected = index == SelectedSlot,
                        }
                ),
            ];
        Preview =
            autotile?.HasValidTileCount() == true
                ? [.. AutotileSample.Draw(autotile).Select(tile => tile is { } index ? PictureOf(index) : null)]
                : [];
        OnPropertyChanged(nameof(Slots));
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedIndex));
        AddCommand.RaiseCanExecuteChanged();
        RenameCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }

    private CroppedBitmap? Crop(int tile)
    {
        var found = Tileset?.Tiles.FirstOrDefault(candidate => candidate.Index == tile);
        if (found is not { Width: > 0 } cell || _module.Atlas.PageBitmap is not { } page)
        {
            return null;
        }

        var area = new PixelRect(cell.SourceX, cell.SourceY, cell.Width, cell.Height);
        return new PixelRect(page.PixelSize).Contains(area) ? new CroppedBitmap(page, area) : null;
    }

    private void Select(int slot)
    {
        SelectedSlot = slot;
        foreach (var candidate in Slots)
        {
            candidate.IsSelected = candidate.Index == slot;
        }
    }

    private void Add()
    {
        if (Tileset is not { Tiles.Length: > 0 } tileset)
        {
            return;
        }

        var name = Enumerable
            .Range(1, int.MaxValue - 1)
            .Select(static number => FormattableString.Invariant($"Autotile {number}"))
            .First(candidate => tileset.Autotiles.All(autotile => autotile.Name != candidate));
        var layout = NewLayout == 0 ? AutotileLayout.Sixteen : AutotileLayout.Blob47;
        var tile = _module.Atlas.Selected?.Index ?? tileset.Tiles[0].Index;
        var added = new AutotileDefinition
        {
            Name = name,
            Layout = layout,
            Tiles = [.. Enumerable.Repeat(tile, AutotileRules.TileCount(layout))],
        };
        var index = tileset.Autotiles.Length;
        Stage(tileset, tileset.Autotiles.Add(added), "Added an autotile.");
        SelectedIndex = index;
    }

    private void Rename()
    {
        var name = Name.Trim();
        if (name.Length == 0)
        {
            _module.Report("Type a name for the autotile.");
            return;
        }

        if (Current is not { } autotile || name == autotile.Name)
        {
            return;
        }

        if (Tileset!.Autotiles.Any(other => other.Name == name))
        {
            _module.Report("Another autotile already has that name.");
            return;
        }

        Replace(SelectedIndex, autotile with { Name = name }, "Renamed the autotile.");
    }

    private void Delete()
    {
        if (Current is not null)
        {
            Stage(Tileset!, Tileset!.Autotiles.RemoveAt(SelectedIndex), "Removed the autotile.");
        }
    }

    private void Replace(int index, AutotileDefinition autotile, string done) =>
        Stage(Tileset!, Tileset!.Autotiles.SetItem(index, autotile), done);

    private void Stage(TilesetDefinition tileset, ImmutableArray<AutotileDefinition> autotiles, string done) =>
        _module.Stage(
            new UpdateDefinitionEdit<TilesetDefinition>(tileset.Id, tileset with { Autotiles = autotiles }),
            done
        );
}
