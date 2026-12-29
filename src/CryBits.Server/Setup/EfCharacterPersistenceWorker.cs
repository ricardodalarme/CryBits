using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Server.Options;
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
public sealed class EfCharacterPersistenceWorker : ICharacterPersistenceWorker, IDisposable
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
        ILogger<EfCharacterPersistenceWorker>? logger = null
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        var gateway = EfCharacterPersistenceGateway.For(
            options.Persistence.Provider == ServerPersistenceProvider.Sqlite
                ? PersistenceProvider.Sqlite
                : PersistenceProvider.Postgres,
            options.ResolveConnectionString()
        );

        var workerOptions = new CharacterPersistenceWorkerOptions
        {
            Capacity = options.Persistence.SnapshotQueueCapacity,
            MaxConcurrentSaves = options.Persistence.MaxConcurrentSaves,
            FlushTimeout = TimeSpan.FromSeconds(options.Persistence.FlushTimeoutSeconds),
        };

        _timeProvider = timeProvider ?? TimeProvider.System;
        _worker = new CharacterPersistenceWorker(gateway, workerOptions, timeProvider, outcome =>
        {
            if (outcome.Disposition == CharacterPersistenceDisposition.Failed)
            {
                logger?.LogError(
                    "Saving character {CharacterId} failed: {Code} {Detail}",
                    outcome.CharacterId,
                    outcome.Error?.Code,
                    outcome.Error?.Message
                );
            }
        });
    }

    /// <inheritdoc />
    public void Dispose() => _worker.Dispose();

    /// <inheritdoc />
    public int SavedCount => _worker.SavedCount;

    /// <inheritdoc />
    public int FailedCount => _worker.FailedCount;

    /// <inheritdoc />
    public int FailingCount => _worker.FailingCount;

    /// <inheritdoc />
    public Task RunAsync(CancellationToken cancellationToken) => _worker.RunAsync(cancellationToken);

    /// <inheritdoc />
    public bool TryEnqueue(Persistence.Records.CharacterRecord record, bool disconnectPriority) =>
        _worker.TryEnqueue(
            record,
            disconnectPriority ? CharacterSnapshotPriority.Disconnect : CharacterSnapshotPriority.Dirty
        );

    /// <inheritdoc />
    public bool HasPending(Guid characterId) => _worker.HasPending(characterId);

    /// <inheritdoc />
    public bool CanEnqueueTrades(int count) => _worker.CanEnqueueTogether(count);

    /// <inheritdoc />
    public bool TryEnqueueJointSave(
        Persistence.Records.CharacterRecord first,
        Persistence.Records.CharacterRecord second,
        string changeType,
        string changeJson,
        Guid changeId,
        System.Collections.Immutable.ImmutableArray<Persistence.Records.ItemHistoryRecord> history = default
    )
    {
        var now = _timeProvider.GetUtcNow();
        return _worker.TryEnqueueTogether(
            first,
            second,
            new Persistence.Outbox.OutboxMessage(changeId, changeType, changeJson, now, ProcessedAt: null, Attempts: 0)
            {
                History = history.IsDefault ? [] : history,
            }
        );
    }

    /// <inheritdoc />
    public bool TryEnqueueChange(Persistence.Records.CharacterRecord record, Persistence.Outbox.OutboxMessage change) =>
        _worker.TryEnqueueWith(record, change);

    /// <inheritdoc />
    public bool IsJointSavePending(Guid changeId) => _worker.IsJointSavePending(changeId);

    /// <inheritdoc />
    public void Forget(Guid characterId) => _worker.Forget(characterId);

    /// <inheritdoc />
    public async Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var result = await _worker.FlushAsync(timeout, cancellationToken).ConfigureAwait(false);
        return result.IsComplete;
    }
}
