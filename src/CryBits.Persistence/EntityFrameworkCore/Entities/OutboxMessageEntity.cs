namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>
/// The stored shape of an <see cref="Outbox.OutboxMessage"/>.
/// </summary>
/// <remarks>
/// Retry metadata is durable: <see cref="NextAttemptAt"/>, <see cref="LastError"/>, and
/// <see cref="DeadLetteredAt"/> survive a restart, so a poison message is recorded rather than dropped.
/// </remarks>
public sealed class OutboxMessageEntity
{
    /// <summary>The message identity used for idempotency.</summary>
    public Guid Id { get; set; }

    /// <summary>The stable message type name.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>The opaque message payload.</summary>
    public string PayloadJson { get; set; } = string.Empty;

    /// <summary>When the side effect was recorded.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>When the message was processed, or <see langword="null"/> while pending.</summary>
    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>The number of failed delivery attempts.</summary>
    public int Attempts { get; set; }

    /// <summary>When the next delivery should be attempted, or <see langword="null"/> when due now.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>The last delivery failure detail, or <see langword="null"/>.</summary>
    public string? LastError { get; set; }

    /// <summary>When the message was poisoned and removed from delivery, or <see langword="null"/>.</summary>
    public DateTimeOffset? DeadLetteredAt { get; set; }
}
