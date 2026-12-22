using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Outcome of decoding one snapshot payload.
/// </summary>
/// <param name="Success"><see langword="true"/> when a complete, valid snapshot was decoded.</param>
/// <param name="Header">Decoded header; the default value on failure.</param>
/// <param name="Spawns">Spawn records in wire order; empty on failure.</param>
/// <param name="Updates">Update records in wire order; empty on failure.</param>
/// <param name="Despawns">Despawn records in wire order; empty on failure.</param>
/// <param name="Error">Structured failure, or <see langword="null"/> on success.</param>
public readonly record struct SnapshotReadResult(
    bool Success,
    SnapshotHeader Header,
    IReadOnlyList<EntitySpawnSnapshot> Spawns,
    IReadOnlyList<EntityUpdateSnapshot> Updates,
    IReadOnlyList<EntityDespawnSnapshot> Despawns,
    SnapshotError? Error);
