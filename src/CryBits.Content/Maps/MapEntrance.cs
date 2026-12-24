using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>
/// Where a character stands after leaving a copy it can no longer be in: at the door that leads into the map.
/// </summary>
public static class MapEntrance
{
    /// <summary>
    /// Finds the place in front of the first warp, in map identifier order, that leads into a map from a
    /// shared map.
    /// </summary>
    /// <param name="maps">The maps of the game.</param>
    /// <param name="map">The copied map.</param>
    /// <param name="source">The shared map the door is on.</param>
    /// <param name="tile">The door tile, or the tile below a warp area.</param>
    /// <returns><see langword="false"/> when no shared map leads into it.</returns>
    public static bool TryFind(MapCatalog maps, MapId map, out MapId source, out TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(maps);

        // MapCatalog.All is in map identifier order, so every host picks the same door.
        foreach (var content in maps.All)
        {
            var definition = content.Definition;
            if (!definition.Copy.IsShared)
            {
                continue;
            }

            foreach (var warp in definition.Warps)
            {
                if (warp.Target.Map == map)
                {
                    (source, tile) = (definition.Id, warp.From);
                    return true;
                }
            }

            foreach (var area in definition.Areas)
            {
                if (area.Kind == MapAreaKind.Warp && area.Warp is { } target && target.Map == map)
                {
                    var below = new WorldPosition(area.Rect.X, (int)area.Rect.Bottom).ToTile();
                    (source, tile) = (definition.Id, below);
                    return true;
                }
            }
        }

        source = default;
        tile = default;
        return false;
    }
}
