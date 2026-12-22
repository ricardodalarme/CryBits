namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// Bits in <see cref="SnapshotHeader.Flags"/> that describe how a snapshot must be read.
/// </summary>
/// <remarks>
/// The flags are wire data. <see cref="None"/> is the zero value so an absent flag set reads as a
/// plain delta snapshot, and every bit must stay stable across protocol revisions.
/// </remarks>
[Flags]
public enum SnapshotFlags : byte
{
    /// <summary>No flag is set: the snapshot is an ordinary delta.</summary>
    None = 0,

    /// <summary>
    /// The snapshot is a full keyframe. The client applies it atomically and resets its baseline.
    /// </summary>
    Keyframe = 1 << 0,

    /// <summary>
    /// The payload is one fragment of a larger snapshot that the client reassembles before applying.
    /// </summary>
    Fragment = 1 << 1,

    /// <summary>The snapshot also carries reliable social state such as party and trade windows.</summary>
    HasSocial = 1 << 2,
}
