using CryBits.Core.Ids;

namespace CryBits.Editor.Folders;

/// <summary>
/// The transparent image in slot 0 of a map's palette. A tile layer has no empty value: a cell nobody
/// painted shows slot 0, so that slot must show nothing.
/// </summary>
internal static class BlankTileAsset
{
    public static readonly AssetId Id = CryBits.Content.Pipeline.Folders.BlankTileAsset.Id;

    public const string Path = CryBits.Content.Pipeline.Folders.BlankTileAsset.Path;
}
