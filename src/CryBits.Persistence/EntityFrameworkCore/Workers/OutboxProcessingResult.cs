namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>The outcome of processing one outbox message.</summary>
public readonly record struct OutboxProcessingResult
{
    private OutboxProcessingResult(bool isSuccess, string? error, bool isRetryable)
    {
        IsSuccess = isSuccess;
        Error = error;
        IsRetryable = isRetryable;
    }

    /// <summary>Returns <see langword="true"/> when the side effect completed.</summary>
    public bool IsSuccess { get; }

    /// <summary>The failure detail, or <see langword="null"/> on success.</summary>
    public string? Error { get; }

    /// <summary>Returns <see langword="true"/> when a later attempt can succeed.</summary>
    public bool IsRetryable { get; }

    /// <summary>Records a completed side effect.</summary>
    /// <returns>A successful result.</returns>
    public static OutboxProcessingResult Ok() => new(true, null, false);

    /// <summary>Records a failure.</summary>
    /// <param name="error">The failure detail.</param>
    /// <param name="isRetryable">Whether a later attempt can succeed.</param>
    /// <returns>A failed result.</returns>
    /// <remarks>A non-retryable failure dead-letters the message immediately.</remarks>
    public static OutboxProcessingResult Failure(string error, bool isRetryable = true) =>
        new(false, string.IsNullOrWhiteSpace(error) ? "The outbox processor failed." : error, isRetryable);
}

/// <summary>Processes one outbox message.</summary>
/// <param name="message">The message to process. Consumers must be idempotent by identity.</param>
/// <param name="cancellationToken">Cancels the side effect.</param>
/// <returns>The processing outcome.</returns>
public delegate Task<OutboxProcessingResult> OutboxMessageProcessor(
    Outbox.OutboxMessage message,
    CancellationToken cancellationToken);
