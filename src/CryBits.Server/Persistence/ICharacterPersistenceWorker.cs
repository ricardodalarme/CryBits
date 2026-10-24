namespace CryBits.Server.Persistence;

/// <summary>
/// The debounced character persistence worker as the runtime sees it.
/// </summary>
/// <remarks>
/// The composition root adapts the EF Core worker to this seam. The runtime only starts it, enqueues a
/// snapshot, and flushes it during shutdown; it never awaits a database write on the tick thread.
/// </remarks>
public interface ICharacterPersistenceWorker
{
    /// <summary>The number of snapshots written since the worker started.</summary>
    int SavedCount { get; }

    /// <summary>The number of snapshots that could not be written since the worker started.</summary>
    int FailedCount { get; }

    /// <summary>Runs the worker until the token is cancelled.</summary>
    /// <param name="cancellationToken">Stops the worker.</param>
    /// <returns>A task that completes when the loop exits.</returns>
    Task RunAsync(CancellationToken cancellationToken);

    /// <summary>Queues one character snapshot for durable storage.</summary>
    /// <param name="record">The record to store.</param>
    /// <param name="disconnectPriority">Whether the write is a disconnect snapshot.</param>
    /// <returns><see langword="true"/> when the snapshot was accepted.</returns>
    bool TryEnqueue(CryBits.Persistence.Models.CharacterRecord record, bool disconnectPriority);

    /// <summary>Stops accepting snapshots and flushes everything already queued.</summary>
    /// <param name="timeout">The flush deadline, or <see langword="null"/> for the configured default.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="true"/> when every snapshot was written before the deadline.</returns>
    Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default);
}
