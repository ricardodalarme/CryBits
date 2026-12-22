namespace CryBits.Networking.Snapshots;

/// <summary>
/// Bandwidth budget for one observer's snapshot.
/// </summary>
/// <param name="MaxSnapshotBytes">Budget of a healthy observer, in bytes.</param>
/// <param name="SlowClientBytes">
/// Reduced budget of an observer whose acknowledgements lag behind the journal.
/// </param>
/// <remarks>
/// The budget is a soft target: the local player is always sent, and a deferred
/// entity remains in the server journal for a later snapshot. The tick never
/// waits for an observer.
/// </remarks>
public readonly record struct SnapshotBandwidthPolicy(
    int MaxSnapshotBytes,
    int SlowClientBytes);
