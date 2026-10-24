namespace CryBits.Server.Options;

/// <summary>
/// Typed configuration of a CryBits server.
/// </summary>
/// <remarks>
/// <para>
/// These values are bound once from configuration and validated at startup. The server reads them
/// through <c>IOptions&lt;ServerOptions&gt;</c>; there is no static context, mutable global, or
/// hardcoded secret.
/// </para>
/// <para>
/// <see cref="ConnectionString"/> and <see cref="ContentServiceEndpoint"/> are deployment values. A
/// command-line configuration provider or environment variables supply them, never source code.
/// </para>
/// </remarks>
public sealed record ServerOptions
{
    /// <summary>The configuration section the host binds by default.</summary>
    public const string SectionName = "Server";

    /// <summary>The lowest supported tick rate.</summary>
    public const int MinRate = 1;

    /// <summary>The highest supported tick rate.</summary>
    public const int MaxRate = 1000;

    /// <summary>The highest supported interest radius, in chunks.</summary>
    public const int MaxInterestRadiusChunks = 32;

    /// <summary>The simulation frequency.</summary>
    public int TickRate { get; init; } = 30;

    /// <summary>The snapshot frequency.</summary>
    public int SnapshotRate { get; init; } = 30;

    /// <summary>The maximum number of concurrent sessions.</summary>
    public int MaxSessions { get; init; } = 1000;

    /// <summary>How many adjacent chunks a session observes.</summary>
    public int InterestRadiusChunks { get; init; } = 2;

    /// <summary>The bounded capacity of one session's network inbox.</summary>
    public int SessionInboxCapacity { get; init; } = 256;

    /// <summary>How long a graceful shutdown may wait, in seconds.</summary>
    public int ShutdownTimeoutSeconds { get; init; } = 30;

    /// <summary>The content service gRPC endpoint. Empty disables the content agent seam.</summary>
    public string ContentServiceEndpoint { get; init; } = "";

    /// <summary>The database connection string. Test hosts supply SQLite; production supplies PostgreSQL.</summary>
    public string ConnectionString { get; init; } = "";

    /// <summary>The QUIC listener settings.</summary>
    public QuicServerOptions Quic { get; init; } = new();

    /// <summary>The durable storage settings.</summary>
    public ServerPersistenceOptions Persistence { get; init; } = new();

    /// <summary>The session lifecycle timeouts.</summary>
    public SessionTimeoutOptions SessionTimeouts { get; init; } = new();

    /// <summary>The password-hashing cost and concurrency settings.</summary>
    public PasswordHashingOptions PasswordHashing { get; init; } = new();

    /// <summary>Builds a validated tick rate from <see cref="TickRate"/>.</summary>
    /// <returns>The tick rate.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate is out of range.</exception>
    public Core.Time.TickRate CreateTickRate() => new(TickRate);

    /// <summary>Builds a validated snapshot rate from <see cref="SnapshotRate"/>.</summary>
    /// <returns>The snapshot rate as a tick rate.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate is out of range.</exception>
    public Core.Time.TickRate CreateSnapshotRate() => new(SnapshotRate);

    /// <summary>Returns the resolved storage connection string.</summary>
    /// <returns>The persistence connection string, falling back to the top-level value.</returns>
    public string ResolveConnectionString() => Persistence.ResolveConnectionString(ConnectionString);

    /// <inheritdoc />
    public override string ToString() =>
        $"tick={TickRate}Hz snapshot={SnapshotRate}Hz maxSessions={MaxSessions} connectionString=***";
}
