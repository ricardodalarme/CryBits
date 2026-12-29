using CryBits.Persistence.EntityFrameworkCore;

namespace CryBits.Server.Options;

/// <summary>
/// Durable storage and persistence-worker settings.
/// </summary>
/// <remarks>
/// A production host verifies the schema instead of mutating it during startup. The <c>--migrate</c>
/// command is the only path that applies migrations.
/// </remarks>
public sealed record ServerPersistenceOptions
{
    /// <summary>The provider the composition root selects.</summary>
    public PersistenceProvider Provider { get; init; } = PersistenceProvider.Sqlite;

    /// <summary>The provider connection string, or blank to use <see cref="ServerOptions.ConnectionString"/>.</summary>
    public string ConnectionString { get; init; } = "";

    /// <summary>The maximum number of characters with a pending snapshot.</summary>
    public int SnapshotQueueCapacity { get; init; } = 512;

    /// <summary>How many snapshots may be written at the same time.</summary>
    public int MaxConcurrentSaves { get; init; } = 8;

    /// <summary>How long a dirty snapshot is coalesced, in seconds.</summary>
    public int SnapshotDebounceSeconds { get; init; } = 5;

    /// <summary>How long a shutdown flush waits for pending snapshots, in seconds.</summary>
    public int FlushTimeoutSeconds { get; init; } = 30;

    /// <summary>The resolved connection string for the selected provider.</summary>
    /// <param name="fallback">The top-level connection string.</param>
    /// <returns>The persistence connection string when set, otherwise <paramref name="fallback"/>.</returns>
    public string ResolveConnectionString(string fallback) =>
        string.IsNullOrWhiteSpace(ConnectionString) ? fallback : ConnectionString;

    /// <inheritdoc />
    public override string ToString() => $"provider={Provider}, connectionString=***";
}
