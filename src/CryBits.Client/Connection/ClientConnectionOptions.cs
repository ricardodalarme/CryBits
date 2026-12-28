using CryBits.Client.Login;

namespace CryBits.Client.Connection;

/// <summary>The outbound server connection: a TLS login, then encrypted UDP.</summary>
public sealed record ClientConnectionOptions
{
    /// <summary>The server host name or literal address.</summary>
    public string Host { get; init; } = "127.0.0.1";

    /// <summary>The server port.</summary>
    public int Port { get; init; } = 7777;

    /// <summary>The version string sent in the opening hello.</summary>
    public string ClientVersion { get; init; } = "crybits-client/1";

    /// <summary>The zone to enter. Protocol v1 does not announce it, so it is configured.</summary>
    public Guid ZoneId { get; init; }

    /// <summary>How long the transport connection may take, in seconds.</summary>
    public int HandshakeTimeoutSeconds { get; init; } = 10;

    /// <summary>How long the protocol handshake may take, in milliseconds.</summary>
    public long ProtocolHandshakeTimeoutMilliseconds { get; init; } = 15_000;

    /// <summary>The TLS login host, or blank to use <see cref="Host"/>.</summary>
    public string LoginHost { get; init; } = string.Empty;

    /// <summary>The TLS login TCP port.</summary>
    public int LoginPort { get; init; } = 7778;

    /// <summary>
    /// The explicit client trust mode, or <see langword="null"/> to resolve it: the certificate is pinned,
    /// and a loopback login host without a <see cref="Pin"/> is accepted as it is.
    /// </summary>
    public LoginTrustMode? TrustMode { get; init; }

    /// <summary>
    /// The server owner's 64 hex digit certificate fingerprint, or blank. It replaces a saved pin of the
    /// same login endpoint.
    /// </summary>
    public string Pin { get; init; } = string.Empty;

    /// <summary>The owner-only pin store file path, or blank for an in-memory store.</summary>
    public string PinStorePath { get; init; } = string.Empty;

    /// <summary>Receives the presented fingerprint and returns the owner-entered 64 hex digits, or null to cancel.</summary>
    public Func<LoginPinRequest, string?>? PinEntry { get; init; }

    /// <summary>How long connecting to and completing the login TLS handshake may take, in seconds.</summary>
    public int LoginTimeoutSeconds { get; init; } = 10;

    /// <summary>The login endpoint and trust settings of this connection.</summary>
    /// <returns>The login options.</returns>
    public LoginOptions Login() =>
        new()
        {
            Host = Host,
            LoginHost = LoginHost,
            LoginPort = LoginPort,
            TrustMode = TrustMode,
            Pin = Pin,
            PinEntry = PinEntry,
            LoginTimeoutSeconds = LoginTimeoutSeconds,
        };
}
