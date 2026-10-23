using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Persistence.Models;
using CryBits.Persistence.Outbox;
using System.Collections.Immutable;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// An in-memory outbox gateway with the same retry semantics as the provider.
/// </summary>
internal sealed class FakeOutboxGateway : IOutboxProcessingGateway
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, OutboxMessage> _messages = [];
    private int _dequeueCalls;

    /// <summary>Overrides the acknowledgement result, used to simulate a concurrent drain.</summary>
    public Func<Guid, Result>? MarkProcessedOverride { get; set; }

    /// <summary>When set, every dequeue fails with this storage error.</summary>
    public Error? DequeueError { get; set; }

    /// <summary>The number of dequeue calls, including failed ones.</summary>
    public int DequeueCalls => Volatile.Read(ref _dequeueCalls);

    /// <summary>Seeds a message without recording an enqueue.</summary>
    /// <param name="message">The message to seed.</param>
    public void Seed(OutboxMessage message)
    {
        lock (_gate)
        {
            _messages[message.Id] = message;
        }
    }

    /// <summary>Returns the stored message.</summary>
    /// <param name="messageId">The message identity.</param>
    /// <returns>The stored message.</returns>
    public OutboxMessage Stored(Guid messageId)
    {
        lock (_gate)
        {
            return _messages[messageId];
        }
    }

    /// <summary>Marks a message processed without going through the ack path.</summary>
    /// <param name="messageId">The message identity.</param>
    /// <param name="processedAt">When the message was processed.</param>
    public void ForceProcessed(Guid messageId, DateTimeOffset processedAt)
    {
        lock (_gate)
        {
            _messages[messageId] = _messages[messageId].MarkProcessed(processedAt);
        }
    }

    /// <inheritdoc />
    public Task<Result<ImmutableArray<OutboxMessage>>> DequeueBatchAsync(
        int maxCount,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _dequeueCalls);

        if (DequeueError is { } error)
        {
            return Task.FromResult(Result<ImmutableArray<OutboxMessage>>.Fail(error));
        }

        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            var batch = _messages.Values
                .Where(message => message.ProcessedAt is null
                    && message.DeadLetteredAt is null
                    && (message.NextAttemptAt is null || message.NextAttemptAt <= now))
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
        CancellationToken cancellationToken)
    {
        if (MarkProcessedOverride is not null)
        {
            return Task.FromResult(MarkProcessedOverride(messageId));
        }

        lock (_gate)
        {
            if (!_messages.TryGetValue(messageId, out var message))
            {
                return Task.FromResult(Result.Fail(
                    PersistenceErrors.NotFoundError($"Outbox message {messageId} does not exist.")));
            }

            if (message.IsProcessed || message.IsDeadLettered)
            {
                return Task.FromResult(Result.Fail(
                    PersistenceErrors.InvalidStateError("The message is already complete.")));
            }

            _messages[messageId] = message.MarkProcessed(processedAt);
            return Task.FromResult(Result.Ok());
        }
    }

    /// <inheritdoc />
    public Task<Result> MarkFailedAsync(
        Guid messageId,
        DateTimeOffset failedAt,
        string? lastError,
        DateTimeOffset? nextAttemptAt,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_messages.TryGetValue(messageId, out var message))
            {
                return Task.FromResult(Result.Fail(
                    PersistenceErrors.NotFoundError($"Outbox message {messageId} does not exist.")));
            }

            if (message.IsProcessed || message.IsDeadLettered)
            {
                return Task.FromResult(Result.Fail(
                    PersistenceErrors.InvalidStateError("The message is already complete.")));
            }

            _messages[messageId] = message.RecordFailedAttempt(failedAt, nextAttemptAt, lastError);
            return Task.FromResult(Result.Ok());
        }
    }

    /// <inheritdoc />
    public Task<Result> DeadLetterAsync(
        Guid messageId,
        DateTimeOffset failedAt,
        string lastError,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_messages.TryGetValue(messageId, out var message))
            {
                return Task.FromResult(Result.Fail(
                    PersistenceErrors.NotFoundError($"Outbox message {messageId} does not exist.")));
            }

            if (message.IsProcessed || message.IsDeadLettered)
            {
                return Task.FromResult(Result.Fail(
                    PersistenceErrors.InvalidStateError("The message is already complete.")));
            }

            _messages[messageId] = message with
            {
                Attempts = Math.Min(message.Attempts + 1, OutboxMessage.MaxAttempts),
                DeadLetteredAt = failedAt,
                NextAttemptAt = null,
                LastError = lastError,
            };
            return Task.FromResult(Result.Ok());
        }
    }
}
