using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;

namespace CryBits.Persistence.Tests.Repositories.Fakes;

/// <summary>An in-memory transactional outbox used to test the drain contract.</summary>
internal sealed class InMemoryOutboxRepository : IOutboxRepository
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, OutboxMessage> _messages = [];

    /// <inheritdoc />
    public Task<Result<OutboxMessage>> EnqueueAsync(
        OutboxMessage message,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (message.IsProcessed || message.IsDeadLettered)
            {
                return Task.FromResult(
                    Result<OutboxMessage>.Fail(
                        PersistenceErrors.InvalidStateError("A new outbox message must still be pending.")
                    )
                );
            }

            if (_messages.ContainsKey(message.Id))
            {
                return Task.FromResult(
                    Result<OutboxMessage>.Fail(
                        PersistenceErrors.DuplicateError($"Outbox message '{message.Id}' already exists.")
                    )
                );
            }

            _messages.Add(message.Id, message);
            return Task.FromResult(Result<OutboxMessage>.Ok(message));
        }
    }

    /// <inheritdoc />
    public Task<Result<ImmutableArray<OutboxMessage>>> DequeueBatchAsync(
        int maxCount,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (maxCount <= 0)
            {
                return Task.FromResult(
                    Result<ImmutableArray<OutboxMessage>>.Fail(
                        PersistenceErrors.InvalidStateError("The batch size must be positive.")
                    )
                );
            }

            var batch = _messages
                .Values.Where(message => !message.IsProcessed && !message.IsDeadLettered)
                .OrderBy(message => message.OccurredAt)
                .ThenBy(message => message.Id)
                .Take(maxCount)
                .ToImmutableArray();

            return Task.FromResult(Result<ImmutableArray<OutboxMessage>>.Ok(batch));
        }
    }

    /// <inheritdoc />
    public Task<Result> MarkProcessedAsync(
        Guid messageId,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_messages.TryGetValue(messageId, out var message))
            {
                return Task.FromResult(
                    Result.Fail(PersistenceErrors.NotFoundError($"Outbox message '{messageId}' does not exist."))
                );
            }

            if (message.IsProcessed || message.IsDeadLettered)
            {
                return Task.FromResult(
                    Result.Fail(
                        PersistenceErrors.InvalidStateError(
                            $"Outbox message '{messageId}' is already processed or dead-lettered."
                        )
                    )
                );
            }

            _messages[messageId] = message.MarkProcessed(processedAt);
            return Task.FromResult(Result.Ok());
        }
    }

    /// <inheritdoc />
    public Task<Result> MarkFailedAsync(
        Guid messageId,
        DateTimeOffset failedAt,
        string? lastError = null,
        DateTimeOffset? nextAttemptAt = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_messages.TryGetValue(messageId, out var message))
            {
                return Task.FromResult(
                    Result.Fail(PersistenceErrors.NotFoundError($"Outbox message '{messageId}' does not exist."))
                );
            }

            if (message.IsProcessed || message.IsDeadLettered)
            {
                return Task.FromResult(
                    Result.Fail(
                        PersistenceErrors.InvalidStateError(
                            $"Outbox message '{messageId}' is already processed or dead-lettered."
                        )
                    )
                );
            }

            _messages[messageId] = message.RecordFailedAttempt(failedAt, nextAttemptAt, lastError);
            return Task.FromResult(Result.Ok());
        }
    }
}
