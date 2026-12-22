namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// Tuning for <see cref="CharacterPersistenceWorker"/>.
/// </summary>
/// <remarks>
/// The defaults are production defaults: a five second debounce coalesces a burst of dirty ticks into one
/// write, and a 512 character bound keeps a stalled database from exhausting memory.
/// </remarks>
public sealed record CharacterPersistenceWorkerOptions
{
    /// <summary>How long a dirty snapshot waits before it is written. Defaults to five seconds.</summary>
    public TimeSpan Debounce { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The maximum number of characters with a pending snapshot. Defaults to 512.</summary>
    public int Capacity { get; init; } = 512;

    /// <summary>
    /// The maximum number of snapshots written at the same time. Defaults to 8.
    /// </summary>
    /// <remarks>
    /// The bound keeps a shutdown flush from opening one database operation per character. Keep it at or
    /// below the provider connection pool size so the workers cannot starve the rest of the process.
    /// </remarks>
    public int MaxConcurrentSaves { get; init; } = 8;

    /// <summary>How long <see cref="CharacterPersistenceWorker.FlushAsync"/> waits by default.</summary>
    public TimeSpan FlushTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long an idle worker sleeps before rechecking deferred work. Defaults to 100 ms.</summary>
    public TimeSpan IdlePollInterval { get; init; }

    /// <summary>Creates the production defaults.</summary>
    public CharacterPersistenceWorkerOptions()
    {
        IdlePollInterval = TimeSpan.FromMilliseconds(100);
    }
}
