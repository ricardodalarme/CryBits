using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>Where an image or sound is used. It starts on the image of the selected tileset.</summary>
public sealed class TilesetUsage : ViewModelBase
{
    private readonly EditorAssetImageSource _images;
    private ContentSnapshot _draft = ContentSnapshot.Empty;
    private AssetUsageIndex _index = AssetUsageIndex.Build(ContentSnapshot.Empty);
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
                Refresh();
            }
        }
    }

    /// <summary>The references as the author reads them, one per document.</summary>
    public IReadOnlyList<UsageRow> Rows { get; private set; } = [];

    /// <summary>Selects an asset.</summary>
    /// <param name="asset">The asset identity.</param>
    public void SelectAsset(AssetId asset) => SelectedAsset = Assets.FirstOrDefault(choice => choice.Id == asset);

    internal void Load(ContentSnapshot? draft)
    {
        _draft = draft ?? ContentSnapshot.Empty;
        _index = AssetUsageIndex.Build(_draft);
        var previous = _selected?.Id;
        Assets =
        [
            .. _draft
                .Assets.Items.Where(static asset => !asset.Id.IsEmpty)
                .DistinctBy(static asset => asset.Id)
                .Select(asset => new AssetChoice(
                    asset.Id,
                    asset.ContentHash,
                    new ImageSize(asset.Width, asset.Height),
                    Path.GetFileName(_images.FileOf(asset.Id))
                        ?? FormattableString.Invariant($"{asset.Kind} · {asset.Id.Value:D}")
                )),
        ];
        OnPropertyChanged(nameof(Assets));
        _selected = Assets.FirstOrDefault(choice => choice.Id == previous);
        OnPropertyChanged(nameof(SelectedAsset));
        Refresh();
    }

    private void Refresh()
    {
        AssetUsage[] usages = _selected is { } asset ? [.. _index.UsageFor(asset.Id)] : [];
        Rows = [.. usages.DistinctBy(static usage => usage.Path).Select(Row)];
        OnPropertyChanged(nameof(Rows));
    }

    private UsageRow Row(AssetUsage usage) => new(NameOf(usage.Path) ?? usage.Description, usage.Kind);

    private string? NameOf(DocumentPath path)
    {
        if (path.Kind == DocumentKind.Definition && path.Type is { } type)
        {
            return DefinitionNames.Find(_draft, type, path.Id);
        }

        return
            path.Kind is DocumentKind.Map or DocumentKind.MapChunk
            && _draft.Maps.TryGet(new MapId(path.Id), out var map)
            ? _draft.Localization.Get(map.Definition.Name)
            : null;
    }
}
