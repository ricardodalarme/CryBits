using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// A despawn record: a wire alias is no longer bound to a live entity.
/// </summary>
/// <remarks>
/// The alias may be reused by a later spawn record. A client must drop the replica entry before it can
/// observe a new spawn for the same alias.
/// </remarks>
/// <param name="Id">The session-scoped alias that left the world.</param>
public readonly record struct EntityDespawnSnapshot(WireEntityId Id);
