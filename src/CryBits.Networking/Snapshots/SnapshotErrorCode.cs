using CryBits.Contracts.Events;
namespace CryBits.Networking.Snapshots;

/// <summary>
/// Classifies why a snapshot payload could not be decoded or fragmented.
/// </summary>
/// <remarks>
/// The numeric values are diagnostic only and are not written to the wire.
/// </remarks>
public enum SnapshotErrorCode : byte
{
    /// <summary>No failure occurred.</summary>
    None = 0,

    /// <summary>The input is shorter than the fixed snapshot header.</summary>
    TruncatedHeader = 1,

    /// <summary>A declared field or section runs past the end of the payload.</summary>
    TruncatedPayload = 2,

    /// <summary>The payload exceeds the configured snapshot size limit.</summary>
    OversizeSnapshot = 3,

    /// <summary>A section declares more records than the configured limit.</summary>
    TooManyEntities = 4,

    /// <summary>A component set declares more components than the configured limit.</summary>
    TooManyComponents = 5,

    /// <summary>A component entry is truncated or declares an impossible length.</summary>
    TruncatedComponent = 6,

    /// <summary>The same component id appears twice in one component set.</summary>
    DuplicateComponent = 7,

    /// <summary>The same alias appears twice in the alias table or two spawns share it.</summary>
    DuplicateAlias = 8,

    /// <summary>The same entity appears twice in the spawn, update, or despawn section.</summary>
    DuplicateEntity = 9,

    /// <summary>An update or despawn refers to an alias the receiver has never seen.</summary>
    UnknownAlias = 10,

    /// <summary>The kind byte is not a declared <see cref="EntityKind"/>.</summary>
    UnknownKind = 11,

    /// <summary>The flags byte sets a bit this protocol version does not define.</summary>
    UnknownFlags = 12,

    /// <summary>A spawn omits a component the replication policy requires for its kind.</summary>
    SpawnMissingRequiredComponent = 13,

    /// <summary>An update component is not covered by the changed-component mask.</summary>
    ComponentMaskMismatch = 14,

    /// <summary>The input contains bytes after the declared snapshot.</summary>
    TrailingBytes = 15,

    /// <summary>A fragment declares a fragment count outside 1..64.</summary>
    InvalidFragmentCount = 16,

    /// <summary>A fragment index is not smaller than its fragment count.</summary>
    InvalidFragmentIndex = 17,

    /// <summary>A fragment payload exceeds the configured MTU-sized limit.</summary>
    OversizeFragment = 18,

    /// <summary>Fragments of one snapshot disagree about the fragment count.</summary>
    FragmentCountMismatch = 19,

    /// <summary>The snapshot is too large to split into the maximum fragment count.</summary>
    SnapshotTooLarge = 20,

    /// <summary>A fragment belongs to a snapshot the receiver already superseded.</summary>
    SupersededSnapshot = 21,

    /// <summary>The fragment set is incomplete and its reassembly window expired.</summary>
    FragmentWindowExpired = 22,

    /// <summary>A keyframe payload exceeds the reliable-transport limit.</summary>
    OversizeKeyframe = 23,

    /// <summary>
    /// The same alias appears in the spawn section and in the update or despawn
    /// section, so the apply order would be ambiguous.
    /// </summary>
    ConflictingAlias = 24,

    /// <summary>
    /// A keyframe carries update records. A keyframe's live set is exactly its
    /// spawn set, so its updates would target aliases the apply step just unbound.
    /// </summary>
    KeyframeUpdate = 25,
}
