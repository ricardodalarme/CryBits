using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// A full zone snapshot that the client applies atomically.
/// </summary>
/// <remarks>
/// Applying a keyframe resets the client's baseline to <paramref name="SnapshotSequence"/>. The payload
/// is opaque here: encoding belongs to the protocol package.
/// </remarks>
/// <param name="Zone">The zone the keyframe describes.</param>
/// <param name="SnapshotSequence">The sequence the client must use as its new baseline.</param>
/// <param name="Payload">The encoded full snapshot.</param>
public readonly record struct KeyframeResponse(
    ZoneId Zone,
    uint SnapshotSequence,
    ReadOnlyMemory<byte> Payload);
