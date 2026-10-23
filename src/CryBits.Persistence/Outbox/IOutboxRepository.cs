using CryBits.Core.Results;
using System.Collections.Immutable;

namespace CryBits.Persistence.Outbox;

/// <summary>
/// The durable transactional outbox.
/// </summary>
/// <remarks>
/// <para>
/// Every method is asynchronous and cancellation-aware. The contract is designed for a dedicated
/// persistence worker; no method may be called on the simulation tick thread.
/// </para>
/// <para>
/// Producing a message happens in the same unit of work as the state change it describes. Draining is
/// a separate step: the worker reads a bounded batch, processes each message, then marks it processed
/// or records a failed attempt. Processing is idempotent by <see cref="OutboxMessage.Id"/>.
/// </para>
/// </remarks>
public interface IOutboxRepository
{
    /// <summary>Appends a pending message.</summary>
    /// <param name="message">The message to append. It must not be processed yet.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The stored message, or <c>persistence.duplicate</c> when the identity already exists.</returns>
    Task<Result<OutboxMessage>> EnqueueAsync(
        OutboxMessage message,
        CancellationToken cancellationToken = default);

    /// <summary>Reads the oldest pending messages.</summary>
    /// <param name="maxCount">The maximum number of messages to return. Must be positive.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Pending messages ordered by <see cref="OutboxMessage.OccurredAt"/> then identity.</returns>
    Task<Result<ImmutableArray<OutboxMessage>>> DequeueBatchAsync(
        int maxCount,
        CancellationToken cancellationToken = default);

    /// <summary>Marks a message as processed.</summary>
    /// <param name="messageId">The message identity.</param>
    /// <param name="processedAt">When the message was processed.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or <c>persistence.not_found</c> when the message does not exist.</returns>
    /// <remarks>A repeated mark for the same message keeps the first processed timestamp.</remarks>
    Task<Result> MarkProcessedAsync(
        Guid messageId,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken = default);

    /// <summary>Records a failed delivery attempt and keeps the message pending.</summary>
    /// <param name="messageId">The message identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or <c>persistence.not_found</c> when the message does not exist.</returns>
    Task<Result> MarkFailedAsync(
        Guid messageId,
        CancellationToken cancellationToken = default);
}
