using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;

namespace CryBits.Client.Replication;

/// <summary>
/// The authoritative state of the local player at one snapshot's acknowledgement.
/// </summary>
/// <remarks>
/// The placement is the state the snapshot describes for the entity the client predicts. A snapshot
/// normally carries it, because a predicted entity must replicate its movement component (ADR-040);
/// when the entity is not in the client's replica the placement is absent.
/// </remarks>
/// <param name="Position">The authoritative placement.</param>
/// <param name="Movement">The authoritative in-flight movement, or <see langword="null"/> when it was not replicated.</param>
public readonly record struct LocalPlayerPlacement(PositionView Position, MovementView? Movement);

/// <summary>
/// Result of offering one decoded snapshot to the replica pipeline.
/// </summary>
/// <param name="Status">What the baseline decided about the snapshot.</param>
/// <param name="SnapshotSequence">The snapshot sequence the result refers to.</param>
/// <param name="ServerTick">The server tick the snapshot was built on.</param>
/// <param name="AckInputSequence">The last client command sequence the server had processed.</param>
/// <param name="Keyframe">Whether the snapshot was a keyframe.</param>
/// <param name="ZoneMismatch">Whether the snapshot described a zone this session is not in.</param>
/// <param name="KeyframeRequest">
/// The keyframe request the pipeline raised, or <see langword="null"/> when none is needed. It is
/// non-null for every <see cref="SnapshotApplyStatus.RequiresKeyframe"/> result, including a
/// <paramref name="ZoneMismatch"/>.
/// </param>
/// <param name="LocalPlayer">
/// The authoritative placement of the predicted entity, or <see langword="null"/> when this session does
/// not predict one or the snapshot did not carry it.
/// </param>
/// <param name="Spawned">Entities created by the snapshot.</param>
/// <param name="Updated">Entities updated by the snapshot.</param>
/// <param name="Despawned">Entities removed by the snapshot.</param>
/// <param name="DroppedSpawns">Spawn records dropped because they carried no usable position.</param>
/// <param name="IgnoredUpdates">Update records tolerated for an alias the client cannot render.</param>
/// <remarks>
/// <para>
/// The tick, the acknowledgement, and the local placement travel with the result so the prediction and
/// the event pipeline never re-read the raw protocol header or re-resolve the replica.
/// </para>
/// <para>
/// The zone is checked before the baseline: a foreign-zone snapshot never advances the baseline or the
/// alias table, and it is reported as <paramref name="ZoneMismatch"/> with a zero
/// <paramref name="KeyframeRequest"/>. Callers can therefore branch on
/// <see cref="ZoneMismatch"/> without also having to special-case a missing request. A keyframe from the
/// snapshot channel is the exception: it announces a warp, so the synchronizer adopts its zone before
/// this check. A keyframe response never adopts a zone.
/// </para>
/// </remarks>
public readonly record struct SnapshotSyncResult(
    SnapshotApplyStatus Status,
    uint SnapshotSequence,
    ulong ServerTick,
    uint AckInputSequence,
    bool Keyframe,
    bool ZoneMismatch,
    KeyframeRequestData? KeyframeRequest,
    LocalPlayerPlacement? LocalPlayer,
    int Spawned,
    int Updated,
    int Despawned,
    int DroppedSpawns,
    int IgnoredUpdates
)
{
    /// <summary>Returns whether the snapshot was applied.</summary>
    public bool Applied => Status == SnapshotApplyStatus.Applied;

    /// <summary>Returns whether the snapshot was older than the applied baseline.</summary>
    public bool Superseded => Status == SnapshotApplyStatus.Superseded;

    /// <summary>Returns whether the client must request a keyframe.</summary>
    public bool RequiresKeyframe => Status == SnapshotApplyStatus.RequiresKeyframe;
}
