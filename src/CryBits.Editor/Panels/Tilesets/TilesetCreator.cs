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
        NewTilesetCommand = new RelayCommand(() => CreateTileset(), () => module.Session is not null);
    }

    /// <summary>The command that makes a tileset from <see cref="NewImage"/>.</summary>
    public RelayCommand NewTilesetCommand { get; }

    /// <summary>The images a tileset can be cut from.</summary>
    public IReadOnlyList<AssetChoice> Images { get; private set; } = [];

    /// <summary>The image of the tileset to create.</summary>
    public AssetChoice? NewImage
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The name of the tileset to create.</summary>
    public string NewName
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Makes a tileset from the chosen image, cut into tiles of the game's tile size.</summary>
    /// <returns><see langword="true"/> when the tileset was created.</returns>
    public bool CreateTileset()
    {
        if (_module.Session is null || _module.Draft is not { } draft)
        {
            _module.Report("Open a project before creating a tileset.");
            return false;
        }

        if (NewName.Trim().Length == 0 || NewImage is not { } image)
        {
            _module.Report("Type a name and pick an image. Images are imported under Images and sounds.");
            return false;
        }

        var size = draft.Rules.TileSize;
        var tiles = TileGridBuilder.Build(image.Size, size, size);
        if (tiles.Length == 0)
        {
            _module.Report(FormattableString.Invariant($"The image is smaller than one {size}x{size} tile."));
            return false;
        }

        var (name, text) = GameText.Write(draft.Localization, default, NewName, "tileset", "name");
        var tileset = new TilesetDefinition
        {
            Id = ContentId<TilesetDefinition>.New(),
            Name = name,
            Texture = image.Id,
            TileWidth = size,
            TileHeight = size,
            Tiles = tiles,
        };

        _module.Session.ApplyAll([text!, new AddDefinitionEdit<TilesetDefinition>(tileset)]);
        _module.SelectedTileset = _module.Tilesets.FirstOrDefault(entry => entry.Id == tileset.Id.Value);
        NewName = string.Empty;
        _module.Report(
            FormattableString.Invariant($"Tileset created with {tiles.Length} tiles. Paint with it on a map.")
        );
        _module.RaiseEditStaged();
        return true;
    }

    internal void Load(ContentSnapshot? draft, IReadOnlyList<AssetChoice> assets)
    {
        var chosen = NewImage?.Id;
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
        NewImage = Images.FirstOrDefault(choice => choice.Id == chosen);
        NewTilesetCommand.RaiseCanExecuteChanged();
    }
}
