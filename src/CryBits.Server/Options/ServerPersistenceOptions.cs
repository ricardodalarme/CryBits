namespace CryBits.Server.Options;

/// <summary>
/// Durable storage and persistence-worker settings.
/// </summary>
/// <remarks>
/// <see cref="AutoMigrate"/> is opt-in and defaults to <see langword="false"/>: a production host verifies
/// the schema instead of mutating it during startup. The <c>--migrate</c> command is the explicit path.
/// </remarks>
public sealed record ServerPersistenceOptions
{
    /// <summary>The provider the composition root selects.</summary>
    public ServerPersistenceProvider Provider { get; init; } = ServerPersistenceProvider.Postgres;

    /// <summary>The provider connection string, or blank to use <see cref="ServerOptions.ConnectionString"/>.</summary>
    public string ConnectionString { get; init; } = "";

    /// <summary>Whether the host applies migrations while starting. Defaults to <see langword="false"/>.</summary>
    public bool AutoMigrate { get; init; }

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
    public override string ToString() =>
        $"provider={Provider}, autoMigrate={AutoMigrate}, connectionString=***";
}
