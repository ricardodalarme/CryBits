namespace CryBits.Networking.Snapshots;

/// <summary>
/// Bits in <see cref="SnapshotHeader.Flags"/> that describe how a snapshot must
/// be read.
/// </summary>
/// <remarks>
/// Flags are wire data. <see cref="None"/> is the zero value, so an absent flag
/// set reads as an ordinary delta snapshot, and every bit must stay stable
/// across protocol revisions.
/// </remarks>
[Flags]
public enum SnapshotFlags : byte
{
    /// <summary>No flag is set: the snapshot is an ordinary delta.</summary>
    None = 0,

    /// <summary>
    /// The snapshot is a full keyframe. The client applies it atomically, resets
    /// its baseline, and replaces the replica alias bindings with the keyframe's
    /// aliases.
    /// </summary>
    Keyframe = 1 << 0,

    /// <summary>
    /// The payload is one fragment of a larger snapshot that the client
    /// reassembles before applying.
    /// </summary>
    Fragment = 1 << 1,

    /// <summary>The snapshot also carries reliable social state.</summary>
    HasSocial = 1 << 2,
}
