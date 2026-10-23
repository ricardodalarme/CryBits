using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Movement.Collision;

/// <summary>
/// A live entity-occupancy view for one or more maps.
/// </summary>
/// <remarks>
/// <para>
/// Static content answers whether a tile exists and is authored walkable. Occupancy answers whether
/// another entity currently stands there. The zone owns the spatial index and implements this
/// interface later (W4-D); <see cref="MapCatalogCollision"/> only calls it after the static checks
/// pass.
/// </para>
/// <para>
/// Implementations must be allocation free and must return the same answer for the same inputs
/// within one tick.
/// </para>
/// </remarks>
public interface ITileOccupancy
{
    /// <summary>Determines whether an entity occupies a tile.</summary>
    /// <param name="map">The map to query.</param>
    /// <param name="tile">The tile to query.</param>
    /// <param name="ignore">
    /// The entity that does not count as occupancy. <see cref="EntityHandle.None"/> ignores nothing.
    /// </param>
    /// <returns><see langword="true"/> when an entity other than <paramref name="ignore"/> occupies the tile.</returns>
    bool IsOccupied(MapId map, TilePosition tile, EntityHandle ignore);
}
