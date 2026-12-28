namespace CryBits.Server.Options;

/// <summary>The login and game listener settings.</summary>
public sealed record ServerNetworkOptions
{
    /// <summary>The UDP game address to bind.</summary>
    public string ListenHost { get; init; } = "127.0.0.1";

    /// <summary>The UDP game port, or 0 to pick a free one.</summary>
    public int ListenPort { get; init; } = 7777;

    /// <summary>The TLS login TCP address to bind, or blank to use <see cref="ListenHost"/>.</summary>
    public string LoginHost { get; init; } = string.Empty;

    /// <summary>The address the login listener binds: <see cref="LoginHost"/> or <see cref="ListenHost"/>.</summary>
    public string EffectiveLoginHost => string.IsNullOrWhiteSpace(LoginHost) ? ListenHost.Trim() : LoginHost.Trim();

    /// <summary>
    /// The name or address players type to reach this server. It is needed when a listener binds a wildcard
    /// address such as <c>0.0.0.0</c>, and goes into the login certificate.
    /// </summary>
    public string PublicHost { get; init; } = string.Empty;

    /// <summary>The TLS login TCP port, or 0 to pick a free one.</summary>
    public int LoginPort { get; init; } = 7778;

    /// <summary>
    /// The public game host written into <c>LoginResult</c>, or blank to use <see cref="PublicHost"/> or
    /// <see cref="ListenHost"/>.
    /// It never comes from a request.
    /// </summary>
    public string PublicGameHost { get; init; } = string.Empty;

    /// <summary>The public game port written into <c>LoginResult</c>, or 0 to use the bound UDP port.</summary>
    public int PublicGamePort { get; init; }

    /// <summary>The game host players are told to use.</summary>
    public string EffectivePublicGameHost =>
        !string.IsNullOrWhiteSpace(PublicGameHost) ? PublicGameHost.Trim()
        : !string.IsNullOrWhiteSpace(PublicHost) ? PublicHost.Trim()
        : ListenHost.Trim();

    /// <summary>The login endpoint's certificate configuration.</summary>
    public ServerLoginTlsOptions LoginTls { get; init; } = new();

    /// <summary>The configured connect-token lifetime, in seconds.</summary>
    public int ConnectTokenLifetimeSeconds { get; init; } = 60;

    /// <summary>The most pending connect-token handshakes over UDP.</summary>
    public int MaxPendingSecureHandshakes { get; init; } = 512;

    /// <summary>The most pending handshakes one canonical client address may hold.</summary>
    public int MaxPendingSecureHandshakesPerAddress { get; init; } = 2;

    /// <summary>The most unexpired token-history entries.</summary>
    public int MaxTokenHistory { get; init; } = 4096;

    /// <summary>The most pending tokens one account may hold.</summary>
    public int MaxPendingTokensPerAccount { get; init; } = 8;

    /// <summary>The most concurrent TLS login connections.</summary>
    public int MaxConcurrentLoginConnections { get; init; } = 64;

    /// <summary>The most concurrent TLS login connections of one canonical client address.</summary>
    public int MaxConcurrentLoginConnectionsPerAddress { get; init; } = 4;

    /// <summary>The TLS handshake deadline, in seconds.</summary>
    public int LoginHandshakeTimeoutSeconds { get; init; } = 5;

    /// <summary>The per-connection request deadline, in seconds.</summary>
    public int LoginRequestTimeoutSeconds { get; init; } = 10;

    /// <summary>The most login connections per canonical client address per minute.</summary>
    public int MaxLoginConnectionsPerAddressPerMinute { get; init; } = 30;

    /// <summary>The most connect tokens issued per account per minute.</summary>
    public int MaxTokenIssuancesPerAccountPerMinute { get; init; } = 20;

    /// <summary>The most connect tokens issued per canonical client address per minute.</summary>
    public int MaxTokenIssuancesPerAddressPerMinute { get; init; } = 60;
}
