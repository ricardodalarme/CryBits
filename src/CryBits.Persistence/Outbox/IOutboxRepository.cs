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
/// Producing a message happens in the same unit of work as the state change it describes. Nothing in the
/// product drains the queue yet: messages stay pending until a consumer exists. A consumer reads a bounded
/// batch, processes each message, then marks it processed or records a failed attempt. Processing is
/// idempotent by <see cref="OutboxMessage.Id"/> at the consumer, but acknowledging an already processed
/// row is a contract violation (<c>persistence.invalid_state</c>) so a double drain cannot hide a bug.
/// </para>
/// <para>
/// Retry state is durable: <see cref="OutboxMessage.NextAttemptAt"/>,
/// <see cref="OutboxMessage.LastError"/>, and <see cref="OutboxMessage.DeadLetteredAt"/> survive a
/// restart. Dead-lettered messages leave the pending queue and are kept for inspection, never dropped.
/// </para>
/// <para>Failure matrix:</para>
/// <list type="bullet">
///   <item><description><c>persistence.not_found</c>: the message identity does not exist.</description></item>
///   <item><description><c>persistence.conflict</c>: a concurrent drain changed the message before the acknowledgement.</description></item>
///   <item><description><c>persistence.duplicate</c>: enqueue reuses an existing message identity.</description></item>
///   <item><description><c>persistence.invalid_state</c>: enqueue of a processed/dead-lettered message, a non-positive batch, or an acknowledgement of a processed/dead-lettered message.</description></item>
///   <item><description><c>persistence.unavailable</c>: storage cannot be reached.</description></item>
///   <item><description><see cref="OperationCanceledException"/>: the supplied token is cancelled before the call completes.</description></item>
/// </list>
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

    /// <summary>Reads the oldest pending, non-dead-lettered messages.</summary>
    /// <param name="maxCount">The maximum number of messages to return. Must be positive.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// Pending messages ordered by <see cref="OutboxMessage.OccurredAt"/> then
    /// <see cref="OutboxMessage.Id"/>; the identity tiebreak keeps equal timestamps deterministic.
    /// </returns>
    Task<Result<ImmutableArray<OutboxMessage>>> DequeueBatchAsync(
        int maxCount,
        CancellationToken cancellationToken = default);

    /// <summary>Marks a message as processed.</summary>
    /// <param name="messageId">The message identity.</param>
    /// <param name="processedAt">When the message was processed.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// Success, <c>persistence.not_found</c> when the message does not exist, or
    /// <c>persistence.invalid_state</c> when it is already processed or dead-lettered.
    /// </returns>
    Task<Result> MarkProcessedAsync(
        Guid messageId,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken = default);

    /// <summary>Records a failed delivery attempt with durable retry metadata.</summary>
    /// <param name="messageId">The message identity.</param>
    /// <param name="failedAt">When the attempt failed.</param>
    /// <param name="lastError">The failure detail, or <see langword="null"/> to keep the previous detail.</param>
    /// <param name="nextAttemptAt">When the next attempt is due, or <see langword="null"/> for immediate retry.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// Success, <c>persistence.not_found</c> when the message does not exist, or
    /// <c>persistence.invalid_state</c> when it is already processed or dead-lettered.
    /// </returns>
    /// <remarks>
    /// The attempt count advances and the message stays pending until
    /// <see cref="OutboxMessage.MaxAttempts"/>, at which point it is dead-lettered rather than dropped.
    /// </remarks>
    Task<Result> MarkFailedAsync(
        Guid messageId,
        DateTimeOffset failedAt,
        string? lastError = null,
        DateTimeOffset? nextAttemptAt = null,
        CancellationToken cancellationToken = default);
}
