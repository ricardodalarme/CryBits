using CryBits.Presentation.Views;
using CryBits.Protocol.Snapshots;

namespace CryBits.Client.Runtime.Replication;

/// <summary>
/// Result of offering one decoded snapshot to the replica pipeline.
/// </summary>
/// <param name="Status">What the baseline decided about the snapshot.</param>
/// <param name="SnapshotSequence">The snapshot sequence the result refers to.</param>
/// <param name="KeyframeRequest">
/// The keyframe request the pipeline raised, or <see langword="null"/> when none is needed.
/// </param>
/// <param name="Spawned">Entities created by the snapshot.</param>
/// <param name="Updated">Entities updated by the snapshot.</param>
/// <param name="Despawned">Entities removed by the snapshot.</param>
/// <param name="DroppedSpawns">Spawn records dropped because they carried no usable position.</param>
public readonly record struct SnapshotSyncResult(
    SnapshotApplyStatus Status,
    uint SnapshotSequence,
    KeyframeRequest? KeyframeRequest,
    int Spawned,
    int Updated,
    int Despawned,
    int DroppedSpawns)
{
    /// <summary>Returns whether the snapshot was applied.</summary>
    public bool Applied => Status == SnapshotApplyStatus.Applied;

    /// <summary>Returns whether the snapshot was older than the applied baseline.</summary>
    public bool Superseded => Status == SnapshotApplyStatus.Superseded;

    /// <summary>Returns whether the client must request a keyframe.</summary>
    public bool RequiresKeyframe => Status == SnapshotApplyStatus.RequiresKeyframe;
}
