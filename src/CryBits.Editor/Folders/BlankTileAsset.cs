using CryBits.Core.Ids;
using SkiaSharp;

namespace CryBits.Editor.Folders;

/// <summary>
/// The transparent image in slot 0 of a map's palette. A tile layer has no empty value: a cell nobody
/// painted shows slot 0, so that slot must show nothing.
/// </summary>
internal static class BlankTileAsset
{
    public static readonly AssetId Id = new(Guid.Parse("b1a4c000-0000-4000-8000-000000000001"));

    public const string Path = "textures/blank-tile.png";

    public static byte[] Png()
    {
        // Large enough for any tile size the game may use.
        using var bitmap = new SKBitmap(256, 256);
        bitmap.Erase(SKColors.Transparent);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
