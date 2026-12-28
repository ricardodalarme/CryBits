using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Mapping;
using CryBits.Persistence.Models;
using CryBits.Persistence.Outbox;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>
/// The EF Core implementation of <see cref="IOutboxRepository"/>.
/// </summary>
/// <remarks>
/// <para>
/// Retry state is advanced with a version-guarded update on the attempt count, so two workers draining
/// the same row cannot both record an attempt: the loser gets <c>persistence.conflict</c> instead of
/// resetting the retry budget.
/// </para>
/// <para>
/// Dead-lettering is decided by <see cref="OutboxMessage.RecordFailedAttempt(DateTimeOffset, DateTimeOffset?, string?)"/>
/// once <see cref="OutboxMessage.MaxAttempts"/> is reached; the row stays in the table for inspection.
/// </para>
/// </remarks>
public sealed class EfOutboxRepository : IOutboxRepository
{
    private readonly CryBitsDbContext _context;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the repository over a provider scope.</summary>
    /// <param name="context">The context owned by the same unit of work.</param>
    /// <param name="timeProvider">The clock used to decide which retries are due, or <see langword="null"/> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfOutboxRepository(CryBitsDbContext context, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<Result<OutboxMessage>> EnqueueAsync(
        OutboxMessage message,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.IsProcessed || message.IsDeadLettered)
        {
            return Result<OutboxMessage>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"Outbox message {message.Id} is already processed or dead-lettered and cannot be enqueued."
                )
            );
        }

        var entity = RecordMapping.ToEntity(message);
        try
        {
            _context.OutboxMessages.Add(entity);
            try
            {
                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _context.Entry(entity).State = EntityState.Detached;
            }

            return Result<OutboxMessage>.Ok(RecordMapping.ToRecord(entity));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<OutboxMessage>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Enqueuing an outbox message")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<OutboxMessage>>> DequeueBatchAsync(
        int maxCount,
        CancellationToken cancellationToken = default
    )
    {
        if (maxCount <= 0)
        {
            return Result<ImmutableArray<OutboxMessage>>.Fail(
                PersistenceErrors.InvalidStateError("The outbox batch size must be positive.")
            );
        }

        try
        {
            var now = _timeProvider.GetUtcNow();
            var entities = await _context
                .OutboxMessages.AsNoTracking()
                .Where(message =>
                    message.ProcessedAt == null
                    && message.DeadLetteredAt == null
                    && (message.NextAttemptAt == null || message.NextAttemptAt <= now)
                )
                .OrderBy(message => message.OccurredAt)
                .ThenBy(message => message.Id)
                .Take(maxCount)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return Result<ImmutableArray<OutboxMessage>>.Ok([.. entities.Select(RecordMapping.ToRecord)]);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<OutboxMessage>>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Dequeuing the outbox")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result> MarkProcessedAsync(
        Guid messageId,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var current = await LoadAsync(messageId, cancellationToken).ConfigureAwait(false);
            if (current.IsFailure)
            {
                return Result.Fail(current.Error);
            }

            var affected = await _context
                .OutboxMessages.Where(message =>
                    message.Id == messageId && message.ProcessedAt == null && message.DeadLetteredAt == null
                )
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(message => message.ProcessedAt, processedAt.ToUniversalTime()),
                    cancellationToken
                )
                .ConfigureAwait(false);

            return affected == 0
                ? Result.Fail(
                    PersistenceErrors.ConflictError($"Outbox message {messageId} was completed by another drain.")
                )
                : Result.Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(Infrastructure.StorageErrors.Map(exception, "Marking an outbox message processed"));
        }
    }

    /// <inheritdoc />
    public async Task<Result> MarkFailedAsync(
        Guid messageId,
        DateTimeOffset failedAt,
        string? lastError = null,
        DateTimeOffset? nextAttemptAt = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var current = await LoadAsync(messageId, cancellationToken).ConfigureAwait(false);
            if (current.IsFailure)
            {
                return Result.Fail(current.Error);
            }

            OutboxMessage failed;
            try
            {
                failed = current.Value.RecordFailedAttempt(
                    failedAt.ToUniversalTime(),
                    nextAttemptAt?.ToUniversalTime(),
                    lastError
                );
            }
            catch (Exception exception) when (exception is InvalidOperationException or OverflowException)
            {
                return Result.Fail(PersistenceErrors.InvalidStateError(exception.Message));
            }

            var expectedAttempts = current.Value.Attempts;
            var affected = await _context
                .OutboxMessages.Where(message =>
                    message.Id == messageId
                    && message.ProcessedAt == null
                    && message.DeadLetteredAt == null
                    && message.Attempts == expectedAttempts
                )
                .ExecuteUpdateAsync(
                    setters =>
                        setters
                            .SetProperty(message => message.Attempts, failed.Attempts)
                            .SetProperty(message => message.NextAttemptAt, failed.NextAttemptAt)
                            .SetProperty(message => message.LastError, failed.LastError)
                            .SetProperty(message => message.DeadLetteredAt, failed.DeadLetteredAt),
                    cancellationToken
                )
                .ConfigureAwait(false);

            return affected == 0
                ? Result.Fail(
                    PersistenceErrors.ConflictError($"Outbox message {messageId} was changed by another drain.")
                )
                : Result.Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(Infrastructure.StorageErrors.Map(exception, "Recording a failed outbox attempt"));
        }
    }

    private async Task<Result<OutboxMessage>> LoadAsync(Guid messageId, CancellationToken cancellationToken)
    {
        var entity = await _context
            .OutboxMessages.AsNoTracking()
            .SingleOrDefaultAsync(message => message.Id == messageId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return Result<OutboxMessage>.Fail(
                PersistenceErrors.NotFoundError($"Outbox message {messageId} does not exist.")
            );
        }

        var message = RecordMapping.ToRecord(entity);
        return message.IsProcessed || message.IsDeadLettered
            ? Result<OutboxMessage>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"Outbox message {messageId} is already processed or dead-lettered."
                )
            )
            : Result<OutboxMessage>.Ok(message);
    }
}
