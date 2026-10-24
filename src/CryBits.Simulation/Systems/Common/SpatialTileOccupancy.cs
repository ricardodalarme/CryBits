using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Movement.Collision;

namespace CryBits.Simulation.Systems.Common;

/// <summary>
/// Adapts a zone's <see cref="ZoneSpatialIndex"/> to the movement kernel's dynamic occupancy view.
/// </summary>
/// <remarks>
/// The adapter holds an existing index and performs no caching of its own: every query reflects the
/// index as it stands at the call site, so a step that completes earlier in the tick is visible to a
/// later one. The adapter is allocation free on the query path and belongs to exactly one zone.
/// </remarks>
internal sealed class SpatialTileOccupancy : ITileOccupancy
{
    private readonly ZoneSpatialIndex _spatial;

    /// <summary>Creates the adapter over one zone spatial index.</summary>
    /// <param name="spatial">The index the adapter reads.</param>
    /// <exception cref="ArgumentNullException"><paramref name="spatial"/> is <see langword="null"/>.</exception>
    internal SpatialTileOccupancy(ZoneSpatialIndex spatial)
    {
        ArgumentNullException.ThrowIfNull(spatial);
        _spatial = spatial;
    }

    /// <inheritdoc />
    public bool IsOccupied(MapId map, TilePosition tile, EntityHandle ignore)
    {
        var occupant = _spatial.FindBlockingEntity(map, tile);
        return occupant.HasValue && occupant.Value != ignore;
    }
}
