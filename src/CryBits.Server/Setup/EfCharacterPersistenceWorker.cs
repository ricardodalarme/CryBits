using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Server.Accounts;
using CryBits.Server.Saving;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Setup;

/// <summary>
/// Adapts the EF Core character worker to the server's persistence seam.
/// </summary>
/// <remarks>
/// The worker owns one in-flight save per character, retries and shutdown priority. The adapter only
/// forwards lifecycle calls, so the server runtime never depends on an EF Core type.
/// </remarks>
public sealed class EfCharacterPersistenceWorker : ICharacterPersistenceWorker
{
    private readonly CharacterPersistenceWorker _worker;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the adapter.</summary>
    /// <param name="options">The server options.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="logger">Receives failed saves, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public EfCharacterPersistenceWorker(
        ServerOptions options,
        TimeProvider? timeProvider = null,
        ILogger<EfCharacterPersistenceWorker>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        var gateway = EfCharacterPersistenceGateway.For(
            options.Persistence.Provider == ServerPersistenceProvider.Sqlite
                ? PersistenceProvider.Sqlite
                : PersistenceProvider.Postgres,
            options.ResolveConnectionString());

        var workerOptions = new CharacterPersistenceWorkerOptions
        {
            Capacity = options.Persistence.SnapshotQueueCapacity,
            MaxConcurrentSaves = options.Persistence.MaxConcurrentSaves,
            FlushTimeout = TimeSpan.FromSeconds(options.Persistence.FlushTimeoutSeconds),
        };

        _timeProvider = timeProvider ?? TimeProvider.System;
        _worker = new CharacterPersistenceWorker(
            gateway,
            workerOptions,
            timeProvider,
            outcome =>
            {
                if (outcome.Disposition == CharacterPersistenceDisposition.Failed)
                {
                    logger?.LogError(
                        "Saving character {CharacterId} failed: {Code} {Detail}",
                        outcome.CharacterId,
                        outcome.Error?.Code,
                        outcome.Error?.Message);
                }
            });
    }

    /// <inheritdoc />
    public int SavedCount => _worker.SavedCount;

    /// <inheritdoc />
    public int FailedCount => _worker.FailedCount;

    /// <inheritdoc />
    public int FailingCount => _worker.FailingCount;

    /// <inheritdoc />
    public Task RunAsync(CancellationToken cancellationToken) => _worker.RunAsync(cancellationToken);

    /// <inheritdoc />
    public bool TryEnqueue(CryBits.Persistence.Models.CharacterRecord record, bool disconnectPriority) =>
        _worker.TryEnqueue(
            record,
            disconnectPriority ? CharacterSnapshotPriority.Disconnect : CharacterSnapshotPriority.Dirty);

    /// <inheritdoc />
    public bool HasPending(Guid characterId) => _worker.HasPending(characterId);

    /// <inheritdoc />
    public bool CanEnqueueTrades(int count) => _worker.CanEnqueueTogether(count);

    /// <inheritdoc />
    public bool TryEnqueueJointSave(
        CryBits.Persistence.Models.CharacterRecord first,
        CryBits.Persistence.Models.CharacterRecord second,
        string changeType,
        string changeJson,
        Guid changeId,
        System.Collections.Immutable.ImmutableArray<CryBits.Persistence.Models.ItemHistoryRecord> history = default)
    {
        var now = _timeProvider.GetUtcNow();
        return _worker.TryEnqueueTogether(
            first,
            second,
            new CryBits.Persistence.Outbox.OutboxMessage(
                changeId, changeType, changeJson, now, ProcessedAt: null, Attempts: 0)
            {
                History = history.IsDefault ? [] : history,
            });
    }

    /// <inheritdoc />
    public bool TryEnqueueChange(
        CryBits.Persistence.Models.CharacterRecord record,
        CryBits.Persistence.Outbox.OutboxMessage change) => _worker.TryEnqueueWith(record, change);

    /// <inheritdoc />
    public bool IsJointSavePending(Guid changeId) => _worker.IsJointSavePending(changeId);

    /// <inheritdoc />
    public async Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var result = await _worker.FlushAsync(timeout, cancellationToken).ConfigureAwait(false);
        return result.IsComplete;
    }
}

/// <summary>
/// Enqueues a drained character snapshot on the persistence worker.
/// </summary>
/// <remarks>
/// A disconnect snapshot is queued at disconnect priority so it is written before routine dirty ticks.
/// The drain does not await the database; the worker's shutdown flush waits for the queue.
/// </remarks>
public sealed class CharacterSessionPersistence : ICharacterSessionPersistence
{
    private readonly ICharacterPersistenceWorker _worker;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the sink.</summary>
    /// <param name="worker">The persistence worker.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="worker"/> is <see langword="null"/>.</exception>
    public CharacterSessionPersistence(ICharacterPersistenceWorker worker, TimeProvider? timeProvider = null)
    {
        _worker = worker ?? throw new ArgumentNullException(nameof(worker));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public ValueTask<Result> EnqueueAsync(
        SessionCharacter snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        cancellationToken.ThrowIfCancellationRequested();

        var now = _timeProvider.GetUtcNow();
        var record = snapshot.Record.WithState(
            snapshot.State,
            snapshot.Record.ContentRevision,
            now,
            now);

        // The worker owns the queue; a rejected snapshot is reported instead of dropped silently.
        if (!_worker.TryEnqueue(record, disconnectPriority: true))
        {
            return ValueTask.FromResult(
                Result.Fail(
                    CryBits.Persistence.PersistenceErrors.UnavailableError(
                        "The character persistence queue is not accepting snapshots.")));
        }

        return ValueTask.FromResult(Result.Ok());
    }
}
