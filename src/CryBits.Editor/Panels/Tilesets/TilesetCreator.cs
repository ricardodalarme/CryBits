using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>Making a tileset from an image.</summary>
public sealed class TilesetCreator : ViewModelBase
{
    private readonly TilesetEditorViewModel _module;

    internal TilesetCreator(TilesetEditorViewModel module)
    {
        _module = module;
        NewTilesetCommand = new AsyncRelayCommand(CreateTilesetAsync, onFault: exception =>
            _module.Report(exception.Message)
        );
    }

    /// <summary>Asks for the name and image of a new tileset.</summary>
    public AsyncRelayCommand NewTilesetCommand { get; }

    /// <summary>The images a tileset can be cut from.</summary>
    public IReadOnlyList<AssetChoice> Images { get; private set; } = [];

    /// <summary>Makes a tileset from the chosen image, cut into tiles of the game's tile size.</summary>
    /// <param name="name">The tileset name.</param>
    /// <param name="image">The image to cut into tiles.</param>
    /// <returns><see langword="true"/> when the tileset was created.</returns>
    public bool CreateTileset(string name, AssetChoice? image)
    {
        if (_module.Draft is not { } draft)
        {
            _module.Report("The project cannot be read, so no tileset was made.");
            return false;
        }

        if (name.Trim().Length == 0 || image is not { } choice)
        {
            _module.Report("Type a name and pick an image. Images are imported under Assets.");
            return false;
        }

        if (!draft.Assets.TryGet(choice.Id, out var asset) || asset.Kind != AssetKind.Texture)
        {
            _module.Report("That image is no longer available. Choose an imported texture.");
            return false;
        }

        var size = draft.Rules.TileSize;
        var tiles = TileGridBuilder.Build(new ImageSize(asset.Width, asset.Height), size, size);
        if (tiles.Length == 0)
        {
            _module.Report(FormattableString.Invariant($"The image is smaller than one {size}x{size} tile."));
            return false;
        }

        var (localizedName, text) = GameText.Write(draft.Localization, default, name.Trim(), "tileset", "name");
        var tileset = new TilesetDefinition
        {
            Id = ContentId<TilesetDefinition>.New(),
            Name = localizedName,
            Texture = choice.Id,
            TileWidth = size,
            TileHeight = size,
            Tiles = tiles,
        };

        _module.Session.ApplyAll([text!, new AddDefinitionEdit<TilesetDefinition>(tileset)]);
        _module.SelectedTileset = _module.Tilesets.FirstOrDefault(entry => entry.Id == tileset.Id.Value);
        _module.Report(
            FormattableString.Invariant($"Tileset created with {tiles.Length} tiles. Paint with it on a map.")
        );
        _module.RaiseEditStaged();
        return true;
    }

    internal void Load(ContentSnapshot? draft, IReadOnlyList<AssetChoice> assets)
    {
        Images = draft is null
            ? []
            :
            [
                .. assets.Where(choice =>
                    draft.Assets.TryGet(choice.Id, out var asset)
                    && asset.Kind == AssetKind.Texture
                    && choice.Id != BlankTileAsset.Id
                ),
            ];
        OnPropertyChanged(nameof(Images));
    }

    private async Task CreateTilesetAsync()
    {
        if (_module.Dialogs is not { } dialogs)
        {
            _module.Report("The editor could not open the New tileset dialog.");
            return;
        }

        var dialog = new NewTilesetDialog(Images) { Title = "New tileset", PrimaryText = "Create" };
        if (await dialogs.ShowAsync(dialog).ConfigureAwait(true) is { } request)
        {
            CreateTileset(request.Name, request.Image);
        }
    }
}
