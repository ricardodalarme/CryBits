using Avalonia.Media.Imaging;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The tilesets of the game, searched and shown with their image.</summary>
public sealed class TilesetList : ViewModelBase, IDisposable
{
    private readonly EditorAssetImageSource _images;
    private readonly Dictionary<string, Bitmap> _sheets = [];
    private TilesetListEntry[] _all = [];
    private TilesetListEntry? _selected;

    internal TilesetList(EditorAssetImageSource images)
    {
        _images = images;
    }

    internal event Action? SelectionChanged;

    /// <summary>Every tileset in the draft.</summary>
    public IReadOnlyList<TilesetListEntry> All => _all;

    /// <summary>The tilesets the search text leaves.</summary>
    public IReadOnlyList<TilesetListEntry> Filtered { get; private set; } = [];

    /// <summary>The search text.</summary>
    public string Filter
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                ApplyFilter();
            }
        }
    } = string.Empty;

    /// <summary>The selected tileset, or <see langword="null"/> when none is selected.</summary>
    public TilesetListEntry? Selected
    {
        get => _selected;
        set
        {
            // The list box clears its selection while its items are replaced or filtered away.
            if (value is not null && SetProperty(ref _selected, value))
            {
                SelectionChanged?.Invoke();
            }
        }
    }

    internal void Load(ContentSnapshot? draft)
    {
        var previous = _selected?.Id;
        _all = draft is null ? [] : [.. draft.Definitions.Tilesets.Items.Select(tileset => Entry(draft, tileset))];
        _selected = _all.FirstOrDefault(entry => entry.Id == previous) ?? _all.FirstOrDefault();
        ApplyFilter();
    }

    private TilesetListEntry Entry(ContentSnapshot draft, TilesetDefinition tileset)
    {
        var caption = FormattableString.Invariant($"{tileset.Tiles.Length} tiles");
        Bitmap? thumbnail = null;
        if (draft.Assets.TryGet(tileset.Texture, out var asset))
        {
            caption = FormattableString.Invariant($"{asset.Width} × {asset.Height} · {caption}");
            thumbnail = Sheet(_images.FileOf(asset.Id));
        }

        var label = DefinitionLabel.For(tileset.Id.Value, tileset.Name, draft.Localization);
        return new TilesetListEntry(tileset.Id.Value, label, caption, thumbnail);
    }

    private Bitmap? Sheet(string? file)
    {
        if (file is null || !File.Exists(file))
        {
            return null;
        }

        if (!_sheets.TryGetValue(file, out var sheet))
        {
            _sheets[file] = sheet = new Bitmap(file);
        }

        return sheet;
    }

    private void ApplyFilter()
    {
        var filter = Filter.Trim();
        Filtered = [.. _all.Where(entry => entry.Label.Contains(filter, StringComparison.OrdinalIgnoreCase))];
        OnPropertyChanged(nameof(All));
        OnPropertyChanged(nameof(Filtered));
        OnPropertyChanged(nameof(Selected));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var sheet in _sheets.Values)
        {
            sheet.Dispose();
        }

        _sheets.Clear();
    }
}
