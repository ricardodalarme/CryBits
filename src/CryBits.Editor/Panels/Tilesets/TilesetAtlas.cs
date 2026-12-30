using System.Collections.Immutable;
using Avalonia.Media.Imaging;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Core.Ids;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The picture of the tileset, its tiles and the one that is selected.</summary>
public sealed class TilesetAtlas : ViewModelBase, IDisposable
{
    private readonly EditorAssetImageSource _images;

    internal TilesetAtlas(EditorAssetImageSource images)
    {
        _images = images;
    }

    /// <summary>The imported page size of the selected tileset.</summary>
    public ImageSize PageSize
    {
        get;
        private set => SetProperty(ref field, value);
    } = ImageSize.Empty;

    /// <summary>The preview bitmap, or <see langword="null"/> when the payload is not held locally.</summary>
    public Bitmap? PageBitmap
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Explains the atlas preview state, including why a page cannot be shown.</summary>
    public string PreviewStatus
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Select a tileset to preview its page.";

    /// <summary>The magnification of the atlas.</summary>
    public double Zoom
    {
        get;
        set => SetProperty(ref field, value);
    } = 2;

    /// <summary>The atlas tiles of the selected tileset or pending grid.</summary>
    public IReadOnlyList<AtlasTileRow> Tiles { get; private set; } = [];

    /// <summary>The tile picked on the atlas.</summary>
    public AtlasTileRow? Selected
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(SelectedTitle));
                OnPropertyChanged(nameof(SelectedSource));
                OnPropertyChanged(nameof(SelectedSize));
                OnPropertyChanged(nameof(SelectedBlocked));
                OnPropertyChanged(nameof(SelectedFlags));
                OnPropertyChanged(nameof(SelectionStatus));
            }
        }
    }

    /// <summary>The heading of the selected tile.</summary>
    public string SelectedTitle =>
        Selected is { } tile ? FormattableString.Invariant($"Selected tile {tile.Index}") : "Selected tile";

    /// <summary>Where the selected tile is in the image.</summary>
    public string SelectedSource => Selected is { } tile ? FormattableString.Invariant($"{tile.X}, {tile.Y}") : "-";

    /// <summary>The size of the selected tile.</summary>
    public string SelectedSize =>
        Selected is { } tile ? FormattableString.Invariant($"{tile.Width} × {tile.Height}") : "-";

    /// <summary>Whether the selected tile is marked as blocked.</summary>
    public string SelectedBlocked => Selected is { Blocked: var blocked } ? (blocked ? "Yes" : "No") : "-";

    /// <summary>How the selected tile is drawn.</summary>
    public string SelectedFlags => Selected?.Flags ?? "-";

    /// <summary>The line under the atlas.</summary>
    public string SelectionStatus =>
        Selected is { } tile
            ? FormattableString.Invariant($"Selected tile {tile.Index} at {tile.X}, {tile.Y}")
            : "Click a tile to see it.";

    internal void Show(ImmutableArray<TilesetTile> tiles)
    {
        var selected = Selected?.Index;
        Tiles =
        [
            .. tiles
                .OrderBy(static tile => tile.Index)
                .Select(static tile => new AtlasTileRow(
                    tile.Index,
                    tile.SourceX,
                    tile.SourceY,
                    tile.Width,
                    tile.Height,
                    tile.Blocked,
                    tile.Flags.ToString()
                )),
        ];
        OnPropertyChanged(nameof(Tiles));
        Selected = Tiles.FirstOrDefault(tile => tile.Index == selected);
    }

    /// <summary>Points the page at an image, or clears it.</summary>
    internal void ShowPage(AssetId asset, ImageSize size)
    {
        PageSize = size;
        var file = asset.IsEmpty ? null : _images.FileOf(asset);
        var held = size.Width > 0 && size.Height > 0 && file is not null && File.Exists(file);
        SetPageBitmap(held ? new Bitmap(file!) : null);
        PreviewStatus =
            size.Width <= 0 || size.Height <= 0 ? "Select a tileset to preview it."
            : held ? FormattableString.Invariant($"{size.Width} × {size.Height}")
            : "The image file is missing.";
    }

    private void SetPageBitmap(Bitmap? bitmap)
    {
        PageBitmap?.Dispose();
        PageBitmap = bitmap;
    }

    /// <inheritdoc />
    public void Dispose() => SetPageBitmap(null);
}
