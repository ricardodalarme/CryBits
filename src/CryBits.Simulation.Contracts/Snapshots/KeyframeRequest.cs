using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// A request for a full zone snapshot when the client's baseline is no longer usable.
/// </summary>
/// <remarks>
/// <para>
/// The request names the last snapshot the client applied. The server answers with a keyframe when its
/// journal no longer covers that baseline, and with a delta otherwise.
/// </para>
/// <para>
/// <see cref="LastSnapshotSequence"/> is zero when the client has applied no snapshot yet, which is a
/// valid request rather than an error: a joining client has nothing to delta against, so the server must
/// answer with a keyframe.
/// </para>
/// </remarks>
/// <param name="Zone">The zone whose snapshot is requested.</param>
/// <param name="LastSnapshotSequence">
/// The last snapshot sequence the client applied, or zero when it has applied none.
/// </param>
public readonly record struct KeyframeRequest(ZoneId Zone, uint LastSnapshotSequence);
