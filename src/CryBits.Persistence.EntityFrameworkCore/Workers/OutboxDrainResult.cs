namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// The result of draining the outbox.
/// </summary>
/// <param name="Processed">The number of messages acknowledged.</param>
/// <param name="Retried">The number of messages scheduled for another attempt.</param>
/// <param name="DeadLettered">The number of messages poisoned.</param>
/// <param name="Failed">The number of messages whose acknowledgement failed.</param>
/// <param name="TimedOut">Whether the drain hit its deadline.</param>
public sealed record OutboxDrainResult(
    int Processed,
    int Retried,
    int DeadLettered,
    int Failed,
    bool TimedOut)
{
    /// <summary>The total number of messages the drain touched.</summary>
    public int Total => Processed + Retried + DeadLettered + Failed;
}
