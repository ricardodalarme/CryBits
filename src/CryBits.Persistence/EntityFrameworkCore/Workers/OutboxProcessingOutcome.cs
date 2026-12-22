namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>What happened to one outbox message.</summary>
public enum OutboxProcessingDisposition
{
    /// <summary>The side effect completed and the message was acknowledged.</summary>
    Processed = 0,

    /// <summary>Another drain acknowledged the message first; this drain did nothing.</summary>
    AlreadyProcessed = 1,

    /// <summary>The attempt failed and the message stays pending with a retry delay.</summary>
    Retried = 2,

    /// <summary>The failure is permanent and the message was dead-lettered.</summary>
    DeadLettered = 3,

    /// <summary>The acknowledgement itself failed; the message state is uncertain.</summary>
    Failed = 4,
}

/// <summary>
/// The result of processing one outbox message.
/// </summary>
/// <param name="MessageId">The message identity.</param>
/// <param name="Disposition">What happened to the message.</param>
/// <param name="Attempts">The attempt count recorded after the outcome.</param>
/// <param name="Error">The failure detail, or <see langword="null"/>.</param>
public sealed record OutboxProcessingOutcome(
    Guid MessageId,
    OutboxProcessingDisposition Disposition,
    int Attempts,
    string? Error);
