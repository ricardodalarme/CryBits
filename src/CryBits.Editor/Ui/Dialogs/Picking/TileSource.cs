using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Assets;

namespace CryBits.Editor.Ui.Dialogs.Picking;

/// <summary>A map cell the author chose.</summary>
/// <param name="Map">The map.</param>
/// <param name="Tile">The cell.</param>
public readonly record struct TileChoice(MapId Map, TilePosition Tile);

/// <summary>Where the "pick on map" dialog reads its maps and pictures from.</summary>
/// <param name="Content">The open project now, or <see langword="null"/>.</param>
/// <param name="Images">The pictures of the open project.</param>
public sealed record TileSource(Func<ContentSnapshot?> Content, IAssetImageSource Images);

/// <summary>Asks for a map cell through the editor's dialogs.</summary>
public static class TilePicking
{
    /// <summary>Shows the map and lets the author click a cell.</summary>
    /// <param name="dialogs">The dialogs.</param>
    /// <param name="map">The map shown first; the first map when unknown.</param>
    /// <param name="tile">The cell chosen now.</param>
    /// <returns>The chosen cell, or <see langword="null"/> when cancelled or nothing can be shown.</returns>
    public static async Task<TileChoice?> PickTileAsync(this IEditorDialogs dialogs, MapId map, TilePosition tile)
    {
        if (dialogs.Tiles is not { } source || source.Content() is not { Maps.Items.Count: > 0 } content)
        {
            return null;
        }

        using var dialog = new TilePickDialog(source.Images, content, map, tile)
        {
            Title = "Pick a tile",
            PrimaryText = "Use this tile",
        };
        return await dialogs.ShowAsync(dialog).ConfigureAwait(true);
    }
}
