namespace CryBits.Persistence.Outbox;

/// <summary>
/// One durable side effect written in the same transaction as the state change that produced it.
/// </summary>
/// <remarks>
/// <para>
/// Critical transactions (trade commit, item transfer, level-up) append an outbox message inside the
/// transaction that changes durable state, so the side effect is never lost when the process crashes
/// between the state write and the external call. Consumers are idempotent by <see cref="Id"/>.
/// </para>
/// <para>
/// <see cref="PayloadJson"/> is an opaque document produced by the producer; the persistence layer
/// never interprets it. <see cref="Attempts"/> counts failed delivery attempts and is only advanced by
/// <see cref="RecordFailedAttempt"/>.
/// </para>
/// </remarks>
/// <param name="Id">The message identity used for idempotency.</param>
/// <param name="Type">The stable message type name.</param>
/// <param name="PayloadJson">The opaque message payload.</param>
/// <param name="OccurredAt">When the side effect was recorded.</param>
/// <param name="ProcessedAt">When the message was processed, or <see langword="null"/> while pending.</param>
/// <param name="Attempts">The number of failed delivery attempts.</param>
public sealed record OutboxMessage(
    Guid Id,
    string Type,
    string PayloadJson,
    DateTimeOffset OccurredAt,
    DateTimeOffset? ProcessedAt,
    int Attempts)
{
    private readonly Guid _id = ModelValidation.RequireId(Id, nameof(Id));
    private readonly string _type = ModelValidation.RequireText(Type, nameof(Type));
    private readonly string _payloadJson = ModelValidation.RequireText(PayloadJson, nameof(PayloadJson));
    private readonly int _attempts = ValidateAttempts(Attempts);

    /// <summary>The message identity used for idempotency.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public Guid Id
    {
        get => _id;
        init => _id = ModelValidation.RequireId(value, nameof(Id));
    }

    /// <summary>The stable message type name.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string Type
    {
        get => _type;
        init => _type = ModelValidation.RequireText(value, nameof(Type));
    }

    /// <summary>The opaque message payload.</summary>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    public string PayloadJson
    {
        get => _payloadJson;
        init => _payloadJson = ModelValidation.RequireText(value, nameof(PayloadJson));
    }

    /// <summary>The number of failed delivery attempts.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int Attempts
    {
        get => _attempts;
        init => _attempts = ValidateAttempts(value);
    }

    /// <summary>Returns <see langword="true"/> when the message has already been processed.</summary>
    public bool IsProcessed => ProcessedAt is not null;

    /// <summary>Returns a new message marked as processed.</summary>
    /// <param name="processedAt">When the message was processed.</param>
    /// <returns>
    /// The processed message, or the same instance when it was already processed so a repeated
    /// consumer acknowledgement stays idempotent.
    /// </returns>
    public OutboxMessage MarkProcessed(DateTimeOffset processedAt) =>
        IsProcessed ? this : this with { ProcessedAt = processedAt };

    /// <summary>Returns a new message with one more failed attempt.</summary>
    /// <returns>A new message with <see cref="Attempts"/> incremented.</returns>
    /// <remarks>
    /// A failed attempt applies to a pending message. The processed timestamp is left untouched so the
    /// outbox cannot resurrect a completed message; the repository rejects a failed attempt on an
    /// already processed row.
    /// </remarks>
    /// <exception cref="OverflowException">The attempt count exceeds <see cref="int.MaxValue"/>.</exception>
    public OutboxMessage RecordFailedAttempt() =>
        this with { Attempts = checked(Attempts + 1) };

    private static int ValidateAttempts(int value) =>
        value < 0
            ? throw new ArgumentOutOfRangeException(nameof(Attempts), value, "The attempt count must not be negative.")
            : value;
}
