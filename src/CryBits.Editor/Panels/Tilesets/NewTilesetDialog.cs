using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>The answer of the New tileset dialog.</summary>
public sealed record NewTilesetRequest(string Name, AssetChoice Image);

/// <summary>The name and image for a new tileset.</summary>
public sealed class NewTilesetDialog : EditorDialog<NewTilesetRequest?>
{
    /// <summary>Creates a dialog for the available image assets.</summary>
    /// <param name="images">The images a tileset can be cut from.</param>
    public NewTilesetDialog(IReadOnlyList<AssetChoice> images)
    {
        Images = images;
        Image = images.FirstOrDefault();
    }

    /// <summary>The images a tileset can be cut from.</summary>
    public IReadOnlyList<AssetChoice> Images { get; }

    /// <summary>The name of the tileset.</summary>
    public string Name
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(CanAccept));
            }
        }
    } = string.Empty;

    /// <summary>The image used to make the tileset.</summary>
    public AssetChoice? Image
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanAccept));
            }
        }
    }

    /// <summary>Whether any image assets are available.</summary>
    public bool HasImages => Images.Count > 0;

    /// <summary>What to do when no image can be chosen.</summary>
    public string ImageHint =>
        HasImages
            ? "Choose an imported image to cut into tiles."
            : "Import a texture in Assets before making a tileset.";

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => Name.Trim().Length > 0 && Image is not null;

    /// <inheritdoc />
    public override NewTilesetRequest? Cancelled => null;

    /// <inheritdoc />
    public override NewTilesetRequest? Accepted => CanAccept && Image is { } image ? new(Name.Trim(), image) : null;
}
