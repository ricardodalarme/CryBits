using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;

namespace CryBits.Simulation.Contracts.Events;

/// <summary>
/// A fact: an entity was moved to a tile on a map without walking there.
/// </summary>
/// <remarks>
/// Warps cover map edges, respawns, teleports, and zone handoffs. A client that receives the event must
/// reset its interpolation for the entity instead of bridging the two positions.
/// </remarks>
/// <param name="Entity">The zone-local handle of the warped entity.</param>
/// <param name="FromMap">The map the entity left.</param>
/// <param name="ToMap">The map the entity arrived on.</param>
/// <param name="Position">The tile the entity now occupies.</param>
/// <param name="Tick">The tick at which the warp completed.</param>
public readonly record struct EntityWarpedEvent(
    EntityHandle Entity,
    MapId FromMap,
    MapId ToMap,
    TilePosition Position,
    Tick Tick);
