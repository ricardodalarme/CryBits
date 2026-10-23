using CryBits.Core.Results;
using CryBits.Persistence.Outbox;
using System.Collections.Immutable;

namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// The narrow durable seam the outbox worker needs.
/// </summary>
/// <remarks>
/// The worker owns no context; a gateway opens a fresh provider scope per drain operation so a slow
/// side effect never holds a database connection.
/// </remarks>
public interface IOutboxProcessingGateway
{
    /// <summary>Reads the oldest due pending messages.</summary>
    /// <param name="maxCount">The maximum batch size. Must be positive.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The due messages, or a stable persistence failure.</returns>
    Task<Result<ImmutableArray<OutboxMessage>>> DequeueBatchAsync(
        int maxCount,
        CancellationToken cancellationToken);

    /// <summary>Marks a message processed.</summary>
    /// <param name="messageId">The message identity.</param>
    /// <param name="processedAt">When the side effect completed.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Success or a stable persistence failure.</returns>
    Task<Result> MarkProcessedAsync(
        Guid messageId,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken);

    /// <summary>Records a retryable failed attempt.</summary>
    /// <param name="messageId">The message identity.</param>
    /// <param name="failedAt">When the attempt failed.</param>
    /// <param name="lastError">The failure detail.</param>
    /// <param name="nextAttemptAt">When the next attempt is due.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Success or a stable persistence failure.</returns>
    Task<Result> MarkFailedAsync(
        Guid messageId,
        DateTimeOffset failedAt,
        string? lastError,
        DateTimeOffset? nextAttemptAt,
        CancellationToken cancellationToken);

    /// <summary>Records a poison message without spending the retry budget.</summary>
    /// <param name="messageId">The message identity.</param>
    /// <param name="failedAt">When the poison was detected.</param>
    /// <param name="lastError">The failure detail.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Success or a stable persistence failure.</returns>
    Task<Result> DeadLetterAsync(
        Guid messageId,
        DateTimeOffset failedAt,
        string lastError,
        CancellationToken cancellationToken);
}
