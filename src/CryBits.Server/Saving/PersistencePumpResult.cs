namespace CryBits.Server.Saving;

/// <summary>
/// What one persistence pump did.
/// </summary>
/// <param name="Enqueued">The snapshots handed to the persistence worker.</param>
/// <param name="Deferred">The snapshots still waiting for their debounce deadline or a free save slot.</param>
/// <param name="Rejected">The snapshots the boundary refused and will retry.</param>
/// <param name="Degraded">Whether the boundary is unhealthy: a save was rejected or a flush failed.</param>
public readonly record struct PersistencePumpResult(int Enqueued, int Deferred, int Rejected, bool Degraded);
