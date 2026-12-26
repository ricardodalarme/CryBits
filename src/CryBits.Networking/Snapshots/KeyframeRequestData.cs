using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// A request for a full zone snapshot when the client's baseline is no longer
/// usable.
/// </summary>
/// <param name="Zone">The zone whose snapshot is requested.</param>
/// <param name="LastSnapshotSequence">
/// The last snapshot sequence the client applied, or zero when it has applied
/// none.
/// </param>
/// <remarks>
/// The request travels on the control channel. The server answers with a keyframe
/// when its journal no longer covers <paramref name="LastSnapshotSequence"/>, and
/// with a delta otherwise. A zero last sequence is a valid request rather than an
/// error: a joining client has nothing to delta against, so the server must answer
/// with a keyframe.
/// </remarks>
public readonly record struct KeyframeRequestData(ZoneId Zone, uint LastSnapshotSequence);
