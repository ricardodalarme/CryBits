using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Assets;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Assets;

/// <summary>One image or sound of the game.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Path">The file, relative to <c>assets/</c>.</param>
public sealed record AssetRow(AssetId Id, string Path)
{
    /// <summary>What the file is.</summary>
    public required AssetKind Kind { get; init; }

    /// <summary>The picture in the list, or <see langword="null"/> for a sound.</summary>
    public IImage? Thumbnail { get; init; }

    /// <summary>The file name.</summary>
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Whether it is a sound or a music track.</summary>
    public bool IsSound => Kind is AssetKind.Sound or AssetKind.Music;

    /// <summary>The folder of the list on the left it belongs to.</summary>
    public string Folder =>
        Kind switch
        {
            AssetKind.Sound => "Sounds",
            AssetKind.Music => "Music",
            AssetKind.SpriteSheet => "Characters",
            _ => Path.Split('/')[0] switch
            {
                "textures" => "Tiles",
                { Length: > 0 } directory => char.ToUpperInvariant(directory[0]) + directory[1..],
                _ => "Other",
            },
        };

    /// <summary>The picture of a sheet shows its first character, not the whole sheet.</summary>
    internal static IImage? ThumbnailOf(AssetDescriptor asset, Bitmap? picture) =>
        picture is not null && asset is { Kind: AssetKind.SpriteSheet, Frames: [var cell, ..] }
            ? new CroppedBitmap(picture, new PixelRect(cell.X, cell.Y, cell.Width, cell.Height))
            : picture;

    /// <inheritdoc />
    public override string ToString() => Name;
}
