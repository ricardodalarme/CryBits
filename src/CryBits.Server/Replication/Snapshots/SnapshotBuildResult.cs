using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;

namespace CryBits.Server.Replication.Snapshots;

/// <summary>
/// What one snapshot build produced.
/// </summary>
public enum SnapshotBuildStatus : byte
{
    /// <summary>A delta snapshot was encoded.</summary>
    Delta = 0,

    /// <summary>A full keyframe was encoded.</summary>
    Keyframe = 1,

    /// <summary>The observer is slow and this tick was skipped instead of queued.</summary>
    Skipped = 2,

    /// <summary>The observer's world cannot be encoded without breaking the wire contract.</summary>
    Invariant = 3,
}

/// <summary>
/// The outcome of one snapshot build for one observer.
/// </summary>
/// <param name="Status">What the build produced.</param>
/// <param name="SnapshotSequence">
/// The snapshot sequence, or zero when the build was skipped or failed and no sequence was spent.
/// </param>
/// <param name="BaselineSequence">The acknowledged baseline the records are encoded against.</param>
/// <param name="ServerTick">The simulation tick the snapshot describes.</param>
/// <param name="SpawnCount">The number of spawn records encoded.</param>
/// <param name="UpdateCount">The number of update records encoded.</param>
/// <param name="DespawnCount">The number of despawn records encoded.</param>
/// <param name="DeferredCount">The number of entity candidates the bandwidth budget postponed.</param>
/// <param name="BytesUsed">The bandwidth budget the encoded entity records consumed.</param>
/// <param name="Payload">
/// The complete encoded snapshot, exactly as it must travel: one payload is one snapshot (ADR-039a).
/// </param>
/// <param name="Error">The invariant failure when <see cref="Status"/> is <see cref="SnapshotBuildStatus.Invariant"/>.</param>
/// <param name="Flow">The client-flow facts the caller applies to the interest manager.</param>
public readonly record struct SnapshotBuildResult(
    SnapshotBuildStatus Status,
    uint SnapshotSequence,
    uint BaselineSequence,
    ulong ServerTick,
    int SpawnCount,
    int UpdateCount,
    int DespawnCount,
    int DeferredCount,
    int BytesUsed,
    ReadOnlyMemory<byte> Payload,
    SnapshotError Error,
    SnapshotFlowHint Flow
)
{
    /// <summary>The zone the snapshot describes, or <see cref="ZoneId.Empty"/> when no zone applies.</summary>
    public ZoneId Zone { get; init; }

    /// <summary>Returns whether the result carries a payload that must be sent.</summary>
    public bool HasPayload => Status is SnapshotBuildStatus.Delta or SnapshotBuildStatus.Keyframe && !Payload.IsEmpty;

    /// <summary>Returns whether the snapshot is a keyframe.</summary>
    public bool IsKeyframe => Status == SnapshotBuildStatus.Keyframe;
}

/// <summary>
/// Why a keyframe request could not be answered.
/// </summary>
public enum KeyframeResponseErrorCode : byte
{
    /// <summary>No failure occurred.</summary>
    None = 0,

    /// <summary>The request payload is not a decodable keyframe request.</summary>
    MalformedRequest = 1,

    /// <summary>The request names a zone the observer is not observing.</summary>
    ZoneMismatch = 2,

    /// <summary>The keyframe the observer needs exceeds the reliable keyframe payload limit.</summary>
    OversizeKeyframe = 3,

    /// <summary>The observer's zone state cannot be encoded without breaking the wire contract.</summary>
    Invariant = 4,
}

/// <summary>
/// The outcome of answering one keyframe request.
/// </summary>
/// <param name="Success">Whether a keyframe response payload was produced.</param>
/// <param name="SnapshotSequence">The snapshot sequence the response carries; zero on failure.</param>
/// <param name="Payload">
/// The encoded generated <c>KeyframeResponse</c> (wire id 10) payload, or empty on failure.
/// </param>
/// <param name="ErrorCode">The structured failure classification.</param>
/// <param name="Error">The snapshot failure that caused an invariant error, when any.</param>
/// <param name="Detail">A deterministic, non-sensitive failure detail.</param>
/// <param name="Replayed">
/// Whether the payload is the cached keyframe of an earlier response instead of a fresh encode. It is
/// still a complete, valid keyframe for the client; it simply costs no encoding.
/// </param>
/// <param name="AlreadySentThisTick">
/// Whether an identical keyframe payload was already handed to the sender on this tick. The reliable
/// ordered channel will deliver that frame, so a duplicate request needs no second send.
/// </param>
public readonly record struct KeyframeResponseResult(
    bool Success,
    uint SnapshotSequence,
    ReadOnlyMemory<byte> Payload,
    KeyframeResponseErrorCode ErrorCode,
    SnapshotError Error,
    string Detail,
    bool Replayed = false,
    bool AlreadySentThisTick = false
)
{
    /// <summary>Builds a failure result.</summary>
    /// <param name="code">Failure classification.</param>
    /// <param name="detail">Deterministic detail.</param>
    /// <param name="error">The underlying snapshot failure, when any.</param>
    /// <returns>A failed result.</returns>
    public static KeyframeResponseResult Fail(
        KeyframeResponseErrorCode code,
        string detail,
        SnapshotError error = default
    ) => new(false, 0, ReadOnlyMemory<byte>.Empty, code, error, detail);
}
