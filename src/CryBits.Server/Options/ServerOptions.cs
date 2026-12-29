using System.Diagnostics.CodeAnalysis;
using CryBits.Core.Time;
using CryBits.Persistence.EntityFrameworkCore;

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
/// <see cref="ConnectionString"/> is a deployment value. A command-line configuration provider or
/// environment variables supply it, never source code.
/// </para>
/// </remarks>
public sealed record ServerOptions
{
    /// <summary>The configuration section the host binds by default.</summary>
    public const string SectionName = "Server";

    private readonly DateTimeOffset _readAt = TimeProvider.System.GetUtcNow();

    /// <summary>The lowest supported tick rate.</summary>
    public const int MinRate = 1;

    /// <summary>The highest supported tick rate.</summary>
    public const int MaxRate = 1000;

    /// <summary>The highest supported interest radius, in chunks.</summary>
    public const int MaxInterestRadiusChunks = 32;

    /// <summary>The simulation frequency.</summary>
    public int TickRate { get; init; } = Core.Time.TickRate.DefaultHertz;

    /// <summary>The snapshot frequency, in snapshots per second.</summary>
    /// <remarks>
    /// The snapshot rate is independent of <see cref="TickRate"/> and never exceeds it: at 30 ticks per
    /// second, 10 Hz builds one snapshot every three ticks, 15 Hz every other tick, and 20 Hz two of every
    /// three ticks. Measured with 200 visible entities changing every tick under 5% snapshot loss and the
    /// 1,100-byte packet budget, per-player snapshot bandwidth is about 10.8 KB/s at 10 Hz, 16.0 KB/s at
    /// 15 Hz, 20.2 KB/s at 20 Hz, and 31.3 KB/s at 30 Hz; every entity updates within six seconds.
    /// </remarks>
    public int SnapshotRate { get; init; } = Core.Time.TickRate.DefaultHertz;

    /// <summary>The maximum number of concurrent sessions.</summary>
    public int MaxSessions { get; init; } = 1000;

    /// <summary>How many adjacent chunks a session observes.</summary>
    public int InterestRadiusChunks { get; init; } = 2;

    /// <summary>The bounded capacity of one session's network inbox.</summary>
    public int SessionInboxCapacity { get; init; } = 1024;

    /// <summary>How long a graceful shutdown may wait, in seconds.</summary>
    public int ShutdownTimeoutSeconds { get; init; } = 30;

    /// <summary>
    /// The zone identities the server simulates, as GUID strings.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A zone is a running map instance, not a content map, so its identity is deployment configuration: a
    /// character's saved state names the zone it was last in, and the server can only admit it to a zone it
    /// actually simulates. An empty list serves every zone the loaded game's maps name (one map is one zone
    /// unless the map names another), or a single default zone when no map names one, so a fresh deployment
    /// admits a player instead of reporting zero zones.
    /// </para>
    /// <para>
    /// Each identity is validated at startup; a duplicate or a non-GUID fails composition rather than being
    /// silently dropped from the layout.
    /// </para>
    /// </remarks>
    [SuppressMessage(
        "Performance",
        "CA1819:Properties should not return arrays",
        Justification = "Configuration binding fills the array from indexed ZoneIds keys."
    )]
    public string[] ZoneIds { get; init; } = [];

    /// <summary>
    /// The most map copies open at once. A warp into a new copy is refused while they are all in use.
    /// </summary>
    public int MaxMapCopies { get; init; } = 64;

    /// <summary>The constant world seed every zone derives its deterministic random streams from.</summary>
    /// <remarks>
    /// <para>
    /// The seed must stay constant for the life of a world: changing it changes every derived draw, so it is
    /// configuration and not a tick-time value. The zone identity is folded in as well, so zones of one host
    /// never share a stream.
    /// </para>
    /// <para>
    /// Zero is <b>accepted</b> and means "no extra world entropy": the zone identity alone seeds that zone's
    /// streams, which is deterministic and still distinct per zone, so it is a legal (if uninteresting)
    /// deployment value rather than a configuration error. The default is one so a fresh deployment is not
    /// seedless by accident.
    /// </para>
    /// </remarks>
    public ulong ZoneWorldSeed { get; init; } = 1;

    /// <summary>The database connection string. Test hosts supply SQLite; production supplies PostgreSQL.</summary>
    public string ConnectionString { get; init; } = "";

    /// <summary>The game folder to run: the output of the content build. Empty runs no game.</summary>
    public string Game { get; init; } = "";

    /// <summary>Whether players may create accounts from the game.</summary>
    public bool OpenRegistration { get; init; } = true;

    /// <summary>
    /// Whether development-only administration such as pausing and stepping the tick is allowed.
    /// </summary>
    /// <remarks>
    /// A normal server leaves this false. Only a development server started by the agent play tools turns
    /// it on, so production exposes no pause or step control.
    /// </remarks>
    public bool Development { get; init; }

    /// <summary>A file a development server records its simulation inputs into, for replay; empty for none.</summary>
    public string Record { get; init; } = "";

    /// <summary>
    /// Whether the clock of the game follows real time, so it goes on while the server is down. Off, a
    /// server starts at the start hour of the rules, which tests and replays rely on.
    /// </summary>
    public bool ClockFollowsRealTime { get; init; }

    /// <summary>The listener address.</summary>
    public ServerNetworkOptions Network { get; init; } = new();

    /// <summary>The durable storage settings.</summary>
    public ServerPersistenceOptions Persistence { get; init; } = new();

    /// <summary>The session lifecycle timeouts.</summary>
    public SessionTimeoutOptions SessionTimeouts { get; init; } = new();

    /// <summary>The automatic backup settings.</summary>
    public ServerBackupOptions Backup { get; init; } = new();

    /// <summary>The password-hashing cost and concurrency settings.</summary>
    public PasswordHashingOptions PasswordHashing { get; init; } = new();

    /// <summary>
    /// Optional OpenTelemetry-compatible admin and lifecycle activities/counters for the
    /// <c>CryBits.Server.Telemetry</c> meter and trace source, switched off by default. The built-in
    /// server metrics and <c>/metrics</c> endpoint are always on and independent of this switch.
    /// </summary>
    public ServerTelemetryOptions Telemetry { get; init; } = new();

    /// <summary>
    /// World ticks that had passed when these options were read. The same for every reader, and zero
    /// unless the clock follows real time; a recorded game never does, so its replay matches.
    /// </summary>
    public ulong ClockOffset =>
        ClockFollowsRealTime && Record.Length == 0
            ? (ulong)Math.Max(0, _readAt.ToUnixTimeSeconds()) * (ulong)TickRate
            : 0;

    /// <summary>Builds a validated tick rate from <see cref="TickRate"/>.</summary>
    /// <returns>The tick rate.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate is out of range.</exception>
    public TickRate CreateTickRate() => new(TickRate);

    /// <summary>Builds a validated snapshot rate from <see cref="SnapshotRate"/>.</summary>
    /// <returns>The snapshot rate as a tick rate.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate is out of range.</exception>
    public TickRate CreateSnapshotRate() => new(SnapshotRate);

    /// <summary>Returns the resolved storage connection string.</summary>
    /// <returns>The persistence connection string, falling back to the top-level value.</returns>
    public string ResolveConnectionString()
    {
        var configured = Persistence.ResolveConnectionString(ConnectionString);
        return string.IsNullOrWhiteSpace(configured) && Persistence.Provider == PersistenceProvider.Sqlite
            ? "Data Source=crybits.db"
            : configured;
    }

    /// <inheritdoc />
    public override string ToString() =>
        $"tick={TickRate}Hz snapshot={SnapshotRate}Hz maxSessions={MaxSessions} openRegistration={OpenRegistration} connectionString=***";
}
