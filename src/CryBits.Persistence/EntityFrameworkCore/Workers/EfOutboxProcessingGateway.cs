using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Repositories;
using Microsoft.EntityFrameworkCore;
using System.Collections.Immutable;

namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// The EF Core gateway for the outbox worker.
/// </summary>
/// <remarks>
/// Each operation opens and disposes its own store. Dead-lettering is a provider concern: it records the
/// poison without spending the remaining retry budget, and keeps the row for inspection.
/// </remarks>
public sealed class EfOutboxProcessingGateway : IOutboxProcessingGateway
{
    private readonly Func<EfPersistenceStore> _storeFactory;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the gateway over a store factory.</summary>
    /// <param name="storeFactory">Creates a new, caller-owned store for one operation.</param>
    /// <param name="timeProvider">The clock used to decide which retries are due, or <see langword="null"/> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="storeFactory"/> is <see langword="null"/>.</exception>
    public EfOutboxProcessingGateway(
        Func<EfPersistenceStore> storeFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(storeFactory);
        _storeFactory = storeFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Creates the gateway for a provider and connection string.</summary>
    /// <param name="provider">The provider to use.</param>
    /// <param name="connectionString">The provider connection string.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <returns>A gateway that opens one store per operation.</returns>
    public static EfOutboxProcessingGateway For(
        PersistenceProvider provider,
        string connectionString,
        TimeProvider? timeProvider = null) =>
        new(
            () => EfPersistenceStore.Create(provider, connectionString, timeProvider),
            timeProvider);

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<Outbox.OutboxMessage>>> DequeueBatchAsync(
        int maxCount,
        CancellationToken cancellationToken)
    {
        await using var store = _storeFactory();
        return await store.Outbox
            .DequeueBatchAsync(maxCount, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> MarkProcessedAsync(
        Guid messageId,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken)
    {
        await using var store = _storeFactory();
        return await store.Outbox
            .MarkProcessedAsync(messageId, processedAt, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> MarkFailedAsync(
        Guid messageId,
        DateTimeOffset failedAt,
        string? lastError,
        DateTimeOffset? nextAttemptAt,
        CancellationToken cancellationToken)
    {
        await using var store = _storeFactory();
        return await store.Outbox
            .MarkFailedAsync(messageId, failedAt, lastError, nextAttemptAt, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> DeadLetterAsync(
        Guid messageId,
        DateTimeOffset failedAt,
        string lastError,
        CancellationToken cancellationToken)
    {
        await using var store = _storeFactory();
        var context = store.Context;

        try
        {
            var current = await context.OutboxMessages
                .AsNoTracking()
                .SingleOrDefaultAsync(message => message.Id == messageId, cancellationToken)
                .ConfigureAwait(false);

            if (current is null)
            {
                return Result.Fail(
                    PersistenceErrors.NotFoundError($"Outbox message {messageId} does not exist."));
            }

            if (current.ProcessedAt is not null || current.DeadLetteredAt is not null)
            {
                return Result.Fail(
                    PersistenceErrors.InvalidStateError(
                        $"Outbox message {messageId} is already processed or dead-lettered."));
            }

            var attempts = Math.Min(current.Attempts + 1, Outbox.OutboxMessage.MaxAttempts);
            var affected = await context.OutboxMessages
                .Where(message => message.Id == messageId
                    && message.ProcessedAt == null
                    && message.DeadLetteredAt == null
                    && message.Attempts == current.Attempts)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.Attempts, attempts)
                        .SetProperty(message => message.NextAttemptAt, (DateTimeOffset?)null)
                        .SetProperty(message => message.LastError, lastError)
                        .SetProperty(message => message.DeadLetteredAt, failedAt.ToUniversalTime()),
                    cancellationToken)
                .ConfigureAwait(false);

            return affected == 0
                ? Result.Fail(
                    PersistenceErrors.ConflictError(
                        $"Outbox message {messageId} was changed by another drain."))
                : Result.Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(
                Infrastructure.StorageErrors.Map(exception, "Dead-lettering an outbox message"));
        }
    }
}
