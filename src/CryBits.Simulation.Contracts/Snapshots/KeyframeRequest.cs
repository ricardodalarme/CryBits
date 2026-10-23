using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// A request for a full zone snapshot when the client's baseline is no longer usable.
/// </summary>
/// <remarks>
/// The request names the last snapshot the client applied. The server answers with a keyframe when its
/// journal no longer covers that baseline, and with a delta otherwise.
/// </remarks>
/// <param name="Zone">The zone whose snapshot is requested.</param>
/// <param name="LastSnapshotSequence">The last snapshot sequence the client applied.</param>
public readonly record struct KeyframeRequest(ZoneId Zone, uint LastSnapshotSequence);
