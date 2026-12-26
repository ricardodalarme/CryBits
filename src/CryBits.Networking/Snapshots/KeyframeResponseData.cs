using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// A full zone snapshot that the client applies atomically.
/// </summary>
/// <param name="Zone">The zone the keyframe describes.</param>
/// <param name="SnapshotSequence">The sequence the client must use as its new baseline.</param>
/// <param name="Payload">
/// The encoded full snapshot. It may be split into fragments when it does not fit
/// one reliable message; <see cref="SnapshotSequence"/> stays the same across the
/// set.
/// </param>
/// <remarks>
/// A keyframe is reliable and resets the client baseline. It is only built after
/// the server confirmed the zone was marked ready, so a client never receives a
/// keyframe for a zone it has not loaded.
/// </remarks>
public readonly record struct KeyframeResponseData(
    ZoneId Zone,
    uint SnapshotSequence,
    ReadOnlyMemory<byte> Payload);
