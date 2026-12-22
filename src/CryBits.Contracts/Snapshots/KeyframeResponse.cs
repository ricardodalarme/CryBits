using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// A full zone snapshot that the client applies atomically.
/// </summary>
/// <remarks>
/// <para>
/// Applying a keyframe resets the client's baseline to <see cref="SnapshotSequence"/>. The payload
/// is opaque here: encoding belongs to the protocol package.
/// </para>
/// <para>
/// <see cref="Payload"/> aliases the producer's buffer; it is not copied. Record equality of two
/// responses therefore compares the memory handle, not the bytes: two responses built from equal but
/// distinct buffers are different values, and comparing payload contents requires an explicit byte
/// comparison.
/// </para>
/// </remarks>
/// <param name="Zone">The zone the keyframe describes.</param>
/// <param name="SnapshotSequence">The sequence the client must use as its new baseline.</param>
/// <param name="Payload">The encoded full snapshot; equality of this record compares the handle, not the bytes.</param>
public readonly record struct KeyframeResponse(
    ZoneId Zone,
    uint SnapshotSequence,
    ReadOnlyMemory<byte> Payload);
