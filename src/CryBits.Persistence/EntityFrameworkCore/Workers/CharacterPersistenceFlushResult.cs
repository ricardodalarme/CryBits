namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// The result of a character worker flush.
/// </summary>
/// <param name="Saved">The number of snapshots written since the worker started.</param>
/// <param name="Failed">The number of snapshots that could not be written since the worker started.</param>
/// <param name="Pending">The number of snapshots still queued, due, deferred, or in flight.</param>
/// <param name="TimedOut">Whether the flush hit its deadline with work remaining.</param>
public sealed record CharacterPersistenceFlushResult(int Saved, int Failed, int Pending, bool TimedOut)
{
    /// <summary>Returns <see langword="true"/> when every snapshot was flushed before the deadline.</summary>
    public bool IsComplete => !TimedOut && Pending == 0;
}
