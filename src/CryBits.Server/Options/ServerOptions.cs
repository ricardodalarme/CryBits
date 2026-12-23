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
    public string[] ZoneIds { get; init; } = [];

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
    /// <remarks>
    /// Kept for configuration compatibility with older servers. Set it to <see langword="false"/> for a
    /// closed server; <see cref="RegistrationMode"/> selects open or invite-only sign-up.
    /// </remarks>
    public bool OpenRegistration { get; init; } = true;

    /// <summary>Who may create a new account.</summary>
    public RegistrationMode RegistrationMode { get; init; } = RegistrationMode.Open;

    /// <summary>A single invite code accepted on an invite-only server.</summary>
    /// <remarks>The code is a secret: it is redacted from <see cref="ToString"/> and never logged.</remarks>
    public string InviteCode { get; init; } = "";

    /// <summary>Invite codes accepted on an invite-only server.</summary>
    /// <remarks>The codes are secrets: they are redacted from <see cref="ToString"/> and never logged.</remarks>
    public string[] InviteCodes { get; init; } = [];

    /// <summary>The listener address.</summary>
    public ServerNetworkOptions Network { get; init; } = new();

    /// <summary>The durable storage settings.</summary>
    public ServerPersistenceOptions Persistence { get; init; } = new();

    /// <summary>The session lifecycle timeouts.</summary>
    public SessionTimeoutOptions SessionTimeouts { get; init; } = new();

    /// <summary>The password-hashing cost and concurrency settings.</summary>
    public PasswordHashingOptions PasswordHashing { get; init; } = new();

    /// <summary>
    /// Optional OpenTelemetry-compatible admin and lifecycle activities/counters for the
    /// <c>CryBits.Server.Telemetry</c> meter and trace source, switched off by default. The built-in
    /// server metrics and <c>/metrics</c> endpoint are always on and independent of this switch.
    /// </summary>
    public ServerTelemetryOptions Telemetry { get; init; } = new();

    /// <summary>Builds a validated tick rate from <see cref="TickRate"/>.</summary>
    /// <returns>The tick rate.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate is out of range.</exception>
    public Core.Time.TickRate CreateTickRate() => new(TickRate);

    /// <summary>Builds a validated snapshot rate from <see cref="SnapshotRate"/>.</summary>
    /// <returns>The snapshot rate as a tick rate.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate is out of range.</exception>
    public Core.Time.TickRate CreateSnapshotRate() => new(SnapshotRate);

    /// <summary>Returns the sign-up mode after applying the legacy <see cref="OpenRegistration"/> flag.</summary>
    /// <returns>The effective registration mode.</returns>
    public RegistrationMode ResolveRegistrationMode() =>
        OpenRegistration ? RegistrationMode : RegistrationMode.Closed;

    /// <summary>Returns the configured non-blank invite codes, trimmed and de-duplicated.</summary>
    /// <returns>The invite codes, in declaration order.</returns>
    public string[] ResolveInviteCodes()
    {
        var codes = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(InviteCode))
        {
            AddInviteCode(codes, seen, InviteCode);
        }

        foreach (var code in InviteCodes ?? [])
        {
            if (!string.IsNullOrWhiteSpace(code))
            {
                AddInviteCode(codes, seen, code);
            }
        }

        return [.. codes];
    }

    /// <summary>Returns the resolved storage connection string.</summary>
    /// <returns>The persistence connection string, falling back to the top-level value.</returns>
    public string ResolveConnectionString()
    {
        var configured = Persistence.ResolveConnectionString(ConnectionString);
        return string.IsNullOrWhiteSpace(configured) && Persistence.Provider == ServerPersistenceProvider.Sqlite
            ? "Data Source=crybits.db"
            : configured;
    }

    /// <inheritdoc />
    public override string ToString() =>
        $"tick={TickRate}Hz snapshot={SnapshotRate}Hz maxSessions={MaxSessions} registration={ResolveRegistrationMode()} connectionString=*** inviteCodes=***";

    private static void AddInviteCode(List<string> codes, HashSet<string> seen, string code)
    {
        var trimmed = code.Trim();
        if (trimmed.Length > 0 && seen.Add(trimmed))
        {
            codes.Add(trimmed);
        }
    }
}
