using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// The fixed prefix of every snapshot.
/// </summary>
/// <remarks>
/// <para>
/// The header tells the client which delta to decode against and what it has already acknowledged. It is
/// a contract shape only: encoding and decoding belong to the protocol package, not to this type.
/// </para>
/// <para>
/// <see cref="BaselineSequence"/> is the last snapshot the client acknowledged; a baseline older than
/// the server's retention window is answered with a <see cref="SnapshotFlags.Keyframe"/> snapshot
/// instead of a delta. <see cref="AckInputSequence"/> is the last command sequence the server processed
/// for this client, which the client uses for reconciliation.
/// </para>
/// <para>
/// <see cref="Flags"/> is <see cref="SnapshotFlags.None"/> in a default header, so a header that was never
/// filled in claims neither a keyframe, a fragment, nor social data rather than an undefined state.
/// </para>
/// </remarks>
/// <param name="ServerTick">The simulation tick the snapshot was built on.</param>
/// <param name="SnapshotSequence">The monotonically increasing sequence of this snapshot.</param>
/// <param name="BaselineSequence">The snapshot sequence the payload is encoded against.</param>
/// <param name="AckInputSequence">The last client command sequence the server processed.</param>
/// <param name="Zone">The zone the snapshot describes.</param>
/// <param name="Flags">The decoding flags for the snapshot.</param>
public readonly record struct SnapshotHeader(
    ulong ServerTick,
    uint SnapshotSequence,
    uint BaselineSequence,
    uint AckInputSequence,
    ZoneId Zone,
    SnapshotFlags Flags);
