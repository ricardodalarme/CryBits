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

    /// <summary>Whether a snapshot of the character is accepted and not yet stored.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <returns><see langword="true"/> while a write is waiting or running.</returns>
    bool HasPending(Guid characterId);

    /// <summary>Whether a number of joint trade saves would still fit the worker's queue.</summary>
    /// <param name="count">The number of joint saves about to be staged.</param>
    /// <returns>
    /// <see langword="true"/> when the worker is still accepting snapshots and that many joint saves fit
    /// within its configured capacity.
    /// </returns>
    bool CanEnqueueTrades(int count);

    /// <summary>Queues two characters that traded, to be written in one transaction with the trade record.</summary>
    /// <param name="first">The first character after the trade.</param>
    /// <param name="second">The second character after the trade.</param>
    /// <param name="tradeJson">The trade record.</param>
    /// <returns><see langword="true"/> when the pair was accepted.</returns>
    bool TryEnqueueTrade(
        CryBits.Persistence.Models.CharacterRecord first,
        CryBits.Persistence.Models.CharacterRecord second,
        string tradeJson);

    /// <summary>Stops accepting snapshots and flushes everything already queued.</summary>
    /// <param name="timeout">The flush deadline, or <see langword="null"/> for the configured default.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="true"/> when every snapshot was written before the deadline.</returns>
    Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default);
}
