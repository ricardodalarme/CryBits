using CryBits.Content.Catalogs;
using CryBits.Content.Maps.Areas;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Movement;

/// <summary>
/// Starts an event move route toward an exact world point or a named map place.
/// </summary>
/// <remarks>
/// A point route writes the waypoint straight to <see cref="PathFollow"/>. A place route names a
/// <see cref="MapArea.Name"/> and walks to the centre of its rectangle, so a maker can move an actor to
/// "market" or "gate" without repeating coordinates in every event page.
/// </remarks>
public static class EventRoutePlanner
{
    /// <summary>Routes an entity to an exact world point.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity to route.</param>
    /// <param name="point">The destination in world units.</param>
    /// <returns><see langword="true"/> when the entity has a path component to update.</returns>
    public static bool RouteToPoint(World world, EntityHandle handle, WorldPosition point)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.Has<PathFollow>(handle))
        {
            return false;
        }

        using var write = world.Write<PathFollow>(handle);
        write.Value = new PathFollow(point, Active: true);
        return true;
    }

    /// <summary>Routes an entity to the centre of a named place on a map.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity to route.</param>
    /// <param name="map">The map that owns the named area.</param>
    /// <param name="placeName">The authored area name.</param>
    /// <param name="point">The resolved destination when found.</param>
    /// <returns><see langword="true"/> when the place exists and the route was started.</returns>
    public static bool RouteToPlace(
        ContentSnapshot content,
        World world,
        EntityHandle handle,
        MapId map,
        string placeName,
        out WorldPosition point
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(world);
        point = default;
        if (string.IsNullOrWhiteSpace(placeName) || !content.Maps.TryGet(map, out var mapContent))
        {
            return false;
        }

        foreach (var area in mapContent.Definition.Areas)
        {
            if (string.Equals(area.Name, placeName, StringComparison.Ordinal))
            {
                point = area.Rect.Center;
                return RouteToPoint(world, handle, point);
            }
        }

        return false;
    }
}
