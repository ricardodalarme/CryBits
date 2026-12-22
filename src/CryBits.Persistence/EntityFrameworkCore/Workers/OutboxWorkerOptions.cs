namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// Tuning for <see cref="OutboxWorker"/>.
/// </summary>
/// <remarks>
/// The retry policy is bounded: the delay doubles from <see cref="BaseRetryDelay"/> up to
/// <see cref="MaxRetryDelay"/>, and <see cref="Outbox.OutboxMessage.MaxAttempts"/> eventually dead-letters
/// the message instead of retrying forever.
/// </remarks>
public sealed record OutboxWorkerOptions
{
    /// <summary>The maximum number of messages drained per batch. Defaults to 32.</summary>
    public int BatchSize { get; init; } = 32;

    /// <summary>How long an empty worker sleeps before polling again. Defaults to one second.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The delay before the first retry. Defaults to one second.</summary>
    public TimeSpan BaseRetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The retry delay ceiling. Defaults to five minutes.</summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>How long a flush waits by default. Defaults to 30 seconds.</summary>
    public TimeSpan FlushTimeout { get; init; } = TimeSpan.FromSeconds(30);
}
