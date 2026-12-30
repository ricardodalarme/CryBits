using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Usage;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>Where an image or sound is used. It starts on the image of the selected tileset.</summary>
public sealed class TilesetUsage : ViewModelBase
{
    private readonly EditorAssetImageSource _images;
    private AssetChoice? _selected;

    internal TilesetUsage(EditorAssetImageSource images)
    {
        _images = images;
    }

    /// <summary>The draft assets.</summary>
    public IReadOnlyList<AssetChoice> Assets { get; private set; } = [];

    /// <summary>The asset whose references are listed.</summary>
    public AssetChoice? SelectedAsset
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                Used.Show(value?.Id);
            }
        }
    }

    /// <summary>The documents that use it.</summary>
    public AssetUsageList Used { get; } = new();

    /// <summary>Selects an asset.</summary>
    /// <param name="asset">The asset identity.</param>
    public void SelectAsset(AssetId asset) => SelectedAsset = Assets.FirstOrDefault(choice => choice.Id == asset);

    internal void Load(ContentSnapshot? draft)
    {
        var assets = draft?.Assets.Items ?? [];
        var previous = _selected?.Id;
        Assets =
        [
            .. assets
                .Where(static asset => !asset.Id.IsEmpty)
                .DistinctBy(static asset => asset.Id)
                .Select(asset => new AssetChoice(
                    asset.Id,
                    asset.ContentHash,
                    new ImageSize(asset.Width, asset.Height),
                    _images.NameOf(asset.Id) ?? FormattableString.Invariant($"{asset.Kind} · {asset.Id.Value:D}")
                )),
        ];
        OnPropertyChanged(nameof(Assets));
        _selected = Assets.FirstOrDefault(choice => choice.Id == previous);
        OnPropertyChanged(nameof(SelectedAsset));
        Used.Load(draft);
        Used.Show(_selected?.Id);
    }
}
