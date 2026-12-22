namespace CryBits.Networking.Snapshots;

/// <summary>Outcome of offering a snapshot to a client baseline.</summary>
public enum SnapshotApplyStatus : byte
{
    /// <summary>The snapshot was applied and the baseline advanced.</summary>
    Applied = 0,

    /// <summary>The snapshot is not newer than the applied baseline and was discarded.</summary>
    Superseded = 1,

    /// <summary>The snapshot cannot be applied without a keyframe.</summary>
    RequiresKeyframe = 2,
}

/// <summary>Result of applying a snapshot to a baseline.</summary>
/// <param name="Status">What the client should do with the snapshot.</param>
/// <param name="BaselineSequence">Baseline after the operation.</param>
public readonly record struct SnapshotApplyResult(SnapshotApplyStatus Status, uint BaselineSequence)
{
    /// <summary>Returns whether the snapshot was applied.</summary>
    public bool Applied => Status == SnapshotApplyStatus.Applied;

    /// <summary>Returns whether the client must request a keyframe.</summary>
    public bool RequiresKeyframe => Status == SnapshotApplyStatus.RequiresKeyframe;

    /// <summary>Returns whether the snapshot was older than the baseline.</summary>
    public bool Superseded => Status == SnapshotApplyStatus.Superseded;
}
