using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// A despawn record: a wire alias is no longer bound to a live entity.
/// </summary>
/// <param name="Id">The session-scoped alias that left the world.</param>
/// <remarks>
/// Despawns are explicit and ordered after updates. The alias may be reused by a
/// later spawn record, so a client must drop the replica entry before it
/// observes a new spawn for the same alias.
/// </remarks>
public readonly record struct EntityDespawnSnapshot(WireEntityId Id);
