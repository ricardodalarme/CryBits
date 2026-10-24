using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Simulation.Systems.Common;

/// <summary>
/// Keeps a zone's <see cref="ZoneSpatialIndex"/> in step with the authoritative positions a system
/// commits.
/// </summary>
/// <remarks>
/// <para>
/// The index is an explicit structure: nothing subscribes to a spawn or to a component write, so every
/// system that changes <see cref="Position"/> must reconcile it at the call site. This helper performs
/// that reconciliation without the caller having to know whether the entity was indexed yet.
/// </para>
/// <para>
/// Membership is probed through the map-scoped chunk query rather than assumed. A spawner that staged
/// a structural spawn may not have indexed the entity yet, and a direct test fixture may have skipped
/// the seed entirely; in both cases the helper adds the entity at its new position instead of throwing
/// from <see cref="ZoneSpatialIndex.Move"/>.
/// </para>
/// </remarks>
internal static class SpatialIndexSync
{
    /// <summary>
    /// Whether an entity is already present in the chunk bucket of a position.
    /// </summary>
    /// <param name="spatial">The zone spatial index.</param>
    /// <param name="handle">The entity to look for.</param>
    /// <param name="map">The map of the position to probe.</param>
    /// <param name="tile">The tile of the position to probe.</param>
    /// <returns><see langword="true"/> when the entity is indexed at that map and chunk.</returns>
    internal static bool IsIndexed(
        ZoneSpatialIndex spatial,
        EntityHandle handle,
        MapId map,
        TilePosition tile)
    {
        var handles = spatial.QueryChunk(map, ChunkCoord.FromTile(tile));
        for (var i = 0; i < handles.Length; i++)
        {
            if (handles[i] == handle)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reconciles the index after a position change.
    /// </summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="spatial">The zone spatial index.</param>
    /// <param name="handle">The entity that changed position.</param>
    /// <param name="from">The position the index currently holds for the entity.</param>
    /// <param name="to">The position the entity is moving to.</param>
    /// <remarks>
    /// A change that keeps the map and tile -- a sub-tile step or a facing change -- leaves the index
    /// untouched. Otherwise an already indexed entity is moved, and an entity that the index does not
    /// know yet is added at its new position. Players and NPCs carry a
    /// <see cref="CryBits.Simulation.Contracts.Components.Movement"/> component and therefore block
    /// their tile; every other positioned entity is indexed as non-collidable.
    /// </remarks>
    internal static void Reconcile(
        World world,
        ZoneSpatialIndex spatial,
        EntityHandle handle,
        in Position from,
        in Position to)
    {
        if (from.Map == to.Map && from.Tile == to.Tile)
        {
            return;
        }

        var collidable = world.Components.TryGet<MovementComponent>(out _)
            && world.Has<MovementComponent>(handle);

        if (IsIndexed(spatial, handle, from.Map, from.Tile))
        {
            spatial.Move(handle, from, to, collidable);
        }
        else
        {
            spatial.Add(handle, to, collidable);
        }
    }
}
