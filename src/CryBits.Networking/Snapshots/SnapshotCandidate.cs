using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Replication priority of one candidate entity in a snapshot.
/// </summary>
/// <remarks>
/// The numeric order is the sending order when two candidates are otherwise
/// equal: lower values are sent first and deferred last.
/// </remarks>
public enum SnapshotPriority : byte
{
    /// <summary>The observer's own player; never starved by the budget.</summary>
    LocalPlayer = 0,

    /// <summary>A party member.</summary>
    Party = 1,

    /// <summary>A nearby entity inside the interest radius.</summary>
    Nearby = 2,

    /// <summary>A visible entity outside the nearby radius.</summary>
    Normal = 3,
}

/// <summary>
/// One entity's claim on the next snapshot's bandwidth budget.
/// </summary>
/// <param name="Id">Session-scoped alias of the entity.</param>
/// <param name="Priority">Replication priority.</param>
/// <param name="CostBytes">Encoded bytes the entity's records would add.</param>
public readonly record struct SnapshotCandidate(
    WireEntityId Id,
    SnapshotPriority Priority,
    int CostBytes);
