using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Movement.Collision;

namespace CryBits.Contracts.Movement.Free;

/// <summary>The walls of one published map.</summary>
/// <param name="Collision">The collision view over the map catalog.</param>
/// <param name="Map">The map.</param>
public readonly record struct MapWalls(MapCatalogCollision Collision, MapId Map) : IWallGrid
{
    /// <inheritdoc />
    public bool IsSolid(TilePosition tile) => Collision.IsBlocked(Map, tile);

    /// <inheritdoc />
    public FloorTiles FloorsAt(TilePosition tile) => Collision.FloorsAt(Map, tile);
}
