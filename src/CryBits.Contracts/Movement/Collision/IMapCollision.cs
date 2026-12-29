using CryBits.Content.Maps.Areas;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Contracts.Movement.Collision;

/// <summary>
/// Read-only collision and warp queries for the maps a simulation is running.
/// </summary>
/// <remarks>
/// <para>
/// The interface is the only map knowledge the movement kernel and the pathfinder need. It combines
/// authored static content (collision masks and blocked attributes) with a live dynamic occupancy
/// view supplied by the zone that owns the entities on the map.
/// </para>
/// <para>
/// Implementations must be deterministic and allocation free on the query path: the authoritative
/// tick calls these members for every candidate step and every A* neighbour.
/// </para>
/// </remarks>
public interface IMapCollision
{
    /// <summary>Determines whether a tile lies inside the map bounds.</summary>
    /// <param name="map">The map to test.</param>
    /// <param name="tile">The tile to test.</param>
    /// <returns><see langword="true"/> when the tile is inside the half-open map bounds.</returns>
    bool IsInBounds(MapId map, TilePosition tile);

    /// <summary>Determines whether a tile blocks movement for any entity.</summary>
    /// <param name="map">The map to test.</param>
    /// <param name="tile">The tile to test.</param>
    /// <returns>
    /// <see langword="true"/> when the tile is static-blocked or occupied, or when the map or tile
    /// is outside the published content.
    /// </returns>
    bool IsBlocked(MapId map, TilePosition tile);

    /// <summary>Determines whether a tile blocks movement for one entity.</summary>
    /// <param name="map">The map to test.</param>
    /// <param name="tile">The tile to test.</param>
    /// <param name="ignore">
    /// The entity that does not count as occupancy, typically the actor that is about to move or the
    /// entity that is pathfinding. <see cref="EntityHandle.None"/> ignores nothing.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the tile is static-blocked or occupied by another entity, or when
    /// the map or tile is outside the published content.
    /// </returns>
    bool IsBlocked(MapId map, TilePosition tile, EntityHandle ignore);

    /// <summary>Gets the warp authored on a tile.</summary>
    /// <param name="map">The map to query.</param>
    /// <param name="tile">The tile to query.</param>
    /// <returns>The warp target, or <see langword="null"/> when the tile has no warp.</returns>
    WarpTarget? GetWarp(MapId map, TilePosition tile);
}
