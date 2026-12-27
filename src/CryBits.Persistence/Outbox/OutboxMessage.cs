using System.Collections.Immutable;
using CryBits.Persistence.Models;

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
/// <see cref="RecordFailedAttempt()"/>.
/// </para>
/// </remarks>
/// <param name="Id">The message identity used for idempotency.</param>
/// <param name="Type">The stable message type name.</param>
/// <param name="PayloadJson">The opaque message payload.</param>
/// <param name="OccurredAt">When the side effect was recorded.</param>
/// <param name="ProcessedAt">When the message was processed, or <see langword="null"/> while pending.</param>
/// <param name="Attempts">The number of failed delivery attempts.</param>
/// <param name="NextAttemptAt">When the next delivery should be attempted, or <see langword="null"/> when immediately eligible.</param>
/// <param name="LastError">The last delivery failure detail, or <see langword="null"/>.</param>
/// <param name="DeadLetteredAt">When the message was poisoned and removed from delivery, or <see langword="null"/>.</param>
public sealed record OutboxMessage(
    Guid Id,
    string Type,
    string PayloadJson,
    DateTimeOffset OccurredAt,
    DateTimeOffset? ProcessedAt,
    int Attempts,
    DateTimeOffset? NextAttemptAt = null,
    string? LastError = null,
    DateTimeOffset? DeadLetteredAt = null)
{
    /// <summary>The number of failed attempts after which a message is dead-lettered.</summary>
    public const int MaxAttempts = 10;

    /// <summary>
    /// Ledger rows written in the same transaction as this message. They are not part of the stored message.
    /// </summary>
    public ImmutableArray<ItemHistoryRecord> History { get; init; } = [];

    /// <summary>Banks written with this change, in the same transaction.</summary>
    public ImmutableArray<BankRecord> Banks { get; init; } = [];

    private readonly Guid _id = ModelValidation.RequireId(Id, nameof(Id));
    private readonly string _type = ModelValidation.RequireText(Type, nameof(Type));
    private readonly string _payloadJson = ModelValidation.RequireText(PayloadJson, nameof(PayloadJson));
    private readonly int _attempts = ValidateAttempts(Attempts);
    private readonly string? _lastError = OptionalText(LastError, nameof(LastError));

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

    /// <summary>The last delivery failure detail, or <see langword="null"/>.</summary>
    /// <exception cref="ArgumentException">The value is present but blank.</exception>
    public string? LastError
    {
        get => _lastError;
        init => _lastError = OptionalText(value, nameof(LastError));
    }

    /// <summary>Returns <see langword="true"/> when the message has already been processed.</summary>
    public bool IsProcessed => ProcessedAt is not null;

    /// <summary>Returns <see langword="true"/> when the message is poisoned and no longer delivered.</summary>
    public bool IsDeadLettered => DeadLetteredAt is not null;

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
    /// A failed attempt applies only to a pending, non-dead-lettered message. The processed timestamp
    /// is left untouched so the outbox cannot resurrect a completed message; the repository also
    /// rejects a failed attempt on an already processed row with <c>persistence.invalid_state</c>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The message is processed or dead-lettered.</exception>
    /// <exception cref="OverflowException">The attempt count exceeds <see cref="int.MaxValue"/>.</exception>
    public OutboxMessage RecordFailedAttempt()
    {
        EnsureCanFail();
        return this with { Attempts = checked(Attempts + 1) };
    }

    /// <summary>Records a failed attempt with durable retry metadata.</summary>
    /// <param name="failedAt">When the attempt failed.</param>
    /// <param name="nextAttemptAt">When the next attempt is due, or <see langword="null"/> for immediate retry.</param>
    /// <param name="lastError">The failure detail, or <see langword="null"/>.</param>
    /// <returns>
    /// A new message with <see cref="Attempts"/> incremented. At <see cref="MaxAttempts"/> the message
    /// is dead-lettered and <see cref="NextAttemptAt"/> is cleared.
    /// </returns>
    /// <exception cref="InvalidOperationException">The message is processed or dead-lettered.</exception>
    /// <exception cref="OverflowException">The attempt count exceeds <see cref="int.MaxValue"/>.</exception>
    public OutboxMessage RecordFailedAttempt(
        DateTimeOffset failedAt,
        DateTimeOffset? nextAttemptAt = null,
        string? lastError = null)
    {
        EnsureCanFail();

        var attempts = checked(Attempts + 1);
        var deadLetteredAt = attempts >= MaxAttempts ? DeadLetteredAt ?? failedAt : DeadLetteredAt;
        return this with
        {
            Attempts = attempts,
            NextAttemptAt = deadLetteredAt is null ? nextAttemptAt : null,
            LastError = lastError ?? LastError,
            DeadLetteredAt = deadLetteredAt,
        };
    }

    private void EnsureCanFail()
    {
        if (IsProcessed)
        {
            throw new InvalidOperationException("A processed outbox message cannot record a failed attempt.");
        }

        if (IsDeadLettered)
        {
            throw new InvalidOperationException("A dead-lettered outbox message cannot record a failed attempt.");
        }
    }

    private static int ValidateAttempts(int value) =>
        value < 0
            ? throw new ArgumentOutOfRangeException(nameof(Attempts), value, "The attempt count must not be negative.")
            : value;

    private static string? OptionalText(string? value, string parameterName) =>
        value is null ? null : ModelValidation.RequireText(value, parameterName);
}
