namespace CryBits.Server.Saving;

/// <summary>
/// The character persistence worker as the runtime sees it.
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

    /// <summary>The saves that are failing now; zero once each was stored.</summary>
    int FailingCount => 0;

    /// <summary>Runs the worker until the token is cancelled.</summary>
    /// <param name="cancellationToken">Stops the worker.</param>
    /// <returns>A task that completes when the loop exits.</returns>
    Task RunAsync(CancellationToken cancellationToken);

    /// <summary>Queues one character snapshot for durable storage.</summary>
    /// <param name="record">The record to store.</param>
    /// <param name="disconnectPriority">Whether the write is a disconnect snapshot.</param>
    /// <returns><see langword="true"/> when the snapshot was accepted.</returns>
    bool TryEnqueue(Persistence.Records.CharacterRecord record, bool disconnectPriority);

    /// <summary>Whether a snapshot of the character is accepted and not yet stored.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <returns><see langword="true"/> while a write is waiting or running.</returns>
    bool HasPending(Guid characterId);

    /// <summary>Whether a number of joint saves would still fit the worker's queue.</summary>
    /// <param name="count">The number of joint saves about to be staged.</param>
    /// <returns>
    /// <see langword="true"/> when the worker is still accepting snapshots and that many joint saves fit
    /// within its configured capacity.
    /// </returns>
    bool CanEnqueueTrades(int count);

    /// <summary>Queues two characters that changed together, to be written in one transaction with the change record.</summary>
    /// <param name="first">The first character after the change.</param>
    /// <param name="second">The second character after the change.</param>
    /// <param name="changeType">The stable outbox type of the change record that describes the pair.</param>
    /// <param name="changeJson">The opaque change record written in the same transaction.</param>
    /// <param name="changeId">The identity of the change record, used to query whether this exact pair is stored.</param>
    /// <param name="history">Ledger rows written in the same transaction as the pair, or empty.</param>
    /// <returns><see langword="true"/> when the pair was accepted.</returns>
    bool TryEnqueueJointSave(
        Persistence.Records.CharacterRecord first,
        Persistence.Records.CharacterRecord second,
        string changeType,
        string changeJson,
        Guid changeId,
        System.Collections.Immutable.ImmutableArray<Persistence.Records.ItemHistoryRecord> history = default
    );

    /// <summary>Whether the joint save with this exact change identity is still pending.</summary>
    /// <param name="changeId">The identity supplied when the pair was enqueued.</param>
    /// <returns><see langword="true"/> while that pair has not been stored or given up.</returns>
    /// <remarks>
    /// This is the explicit pair-stored completion signal: a poll of <see cref="HasPending"/> could match a
    /// different save of the same character and release the trade fact too early.
    /// </remarks>
    bool IsJointSavePending(Guid changeId);

    /// <summary>Writes one character together with what its change carries, such as a bank.</summary>
    /// <remarks>A worker without transactions refuses, so the move never happens.</remarks>
    bool TryEnqueueChange(Persistence.Records.CharacterRecord record, Persistence.Outbox.OutboxMessage change) => false;

    /// <summary>Releases cached version state for a character that left the world once its writes drain.</summary>
    /// <param name="characterId">The durable character identity.</param>
    void Forget(Guid characterId) { }

    /// <summary>Stops accepting snapshots and flushes everything already queued.</summary>
    /// <param name="timeout">The flush deadline, or <see langword="null"/> for the configured default.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="true"/> when every snapshot was written before the deadline.</returns>
    Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default);
}
