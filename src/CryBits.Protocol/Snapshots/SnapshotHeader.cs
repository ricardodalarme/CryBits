using CryBits.Core.Ids;

namespace CryBits.Protocol.Snapshots;

/// <summary>
/// The fixed prefix of every encoded snapshot.
/// </summary>
/// <param name="ServerTick">The simulation tick the snapshot was built on.</param>
/// <param name="SnapshotSequence">The monotonically increasing sequence of this snapshot.</param>
/// <param name="BaselineSequence">The snapshot sequence the payload is encoded against.</param>
/// <param name="AckInputSequence">The last client command sequence the server processed.</param>
/// <param name="Zone">The zone the snapshot describes.</param>
/// <param name="Flags">The decoding flags for the snapshot.</param>
/// <param name="Map">The map the observer stands on.</param>
/// <remarks>
/// <para>
/// <see cref="BaselineSequence"/> is the last snapshot the client acknowledged.
/// A baseline outside the server journal is answered with a
/// <see cref="SnapshotFlags.Keyframe"/> snapshot instead of a delta.
/// </para>
/// <para>
/// This is the protocol-local wire shape. The server maps its simulation
/// snapshot contracts onto it before encoding, so the protocol package never
/// references <c>CryBits.Simulation.Contracts</c>.
/// </para>
/// </remarks>
public readonly record struct SnapshotHeader(
    ulong ServerTick,
    uint SnapshotSequence,
    uint BaselineSequence,
    uint AckInputSequence,
    ZoneId Zone,
    SnapshotFlags Flags,
    MapId Map = default);
