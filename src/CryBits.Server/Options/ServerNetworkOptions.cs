using CryBits.Networking.Security;

namespace CryBits.Server.Options;

/// <summary>The login endpoint's TLS certificate configuration.</summary>
public sealed record ServerLoginTlsOptions
{
    /// <summary>
    /// The explicit certificate mode, or <see langword="null"/> to resolve it once at startup:
    /// <see cref="LoginCertificateMode.Ca"/> when certificate files are configured, otherwise
    /// <see cref="LoginCertificateMode.Pinned"/>.
    /// </summary>
    public LoginCertificateMode? Mode { get; init; }

    /// <summary>A PEM certificate path supplied by the owner, or blank.</summary>
    public string CertificatePath { get; init; } = string.Empty;

    /// <summary>The PEM private key path matching <see cref="CertificatePath"/>, or blank.</summary>
    public string PrivateKeyPath { get; init; } = string.Empty;

    /// <summary>A PFX/PKCS#12 bundle path supplied by the owner, or blank.</summary>
    public string PfxPath { get; init; } = string.Empty;

    /// <summary>The PFX password, or blank when the bundle has none.</summary>
    public string PfxPassword { get; init; } = string.Empty;

    /// <summary>Where a generated pinned certificate and key live. Defaults to <c>server-data</c>.</summary>
    public string DataDirectory { get; init; } = "server-data";

    /// <summary>
    /// The public login host name or IP literal used in the certificate SAN and validity checks. Defaults
    /// to the configured login host when that is not a wildcard bind address.
    /// </summary>
    public string PublicLoginHost { get; init; } = string.Empty;

    /// <summary>Whether the login listener is enabled. A public server must keep it enabled.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Returns whether any owner-supplied certificate location is configured.</summary>
    public bool HasConfiguredCertificate =>
        !string.IsNullOrWhiteSpace(CertificatePath)
        || !string.IsNullOrWhiteSpace(PrivateKeyPath)
        || !string.IsNullOrWhiteSpace(PfxPath);
}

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

    /// <summary>
    /// Explicitly allows the local loopback trusted path. It is valid only when both the game and login
    /// listeners bind loopback addresses.
    /// </summary>
    public bool AllowLoopbackTrusted { get; init; }

    /// <summary>The configured connect-token lifetime, in seconds.</summary>
    public int ConnectTokenLifetimeSeconds { get; init; } = 60;

    /// <summary>The most pending connect-token handshakes over UDP.</summary>
    public int MaxPendingSecureHandshakes { get; init; } = 512;

    /// <summary>The most pending handshakes one canonical client address may hold.</summary>
    public int MaxPendingSecureHandshakesPerAddress { get; init; } = 8;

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
