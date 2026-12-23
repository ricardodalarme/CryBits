using CryBits.Client.Login;

namespace CryBits.Client;

/// <summary>What a player's program needs to know to reach a game.</summary>
public sealed record ClientCompositionOptions
{
    /// <summary>The server to connect to.</summary>
    public ClientConnectionOptions Connection { get; init; } = new();
}

/// <summary>The outbound server connection. Traffic is UDP and not encrypted: localhost and LAN only.</summary>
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
    /// The explicit client trust mode, or <see langword="null"/> to resolve it: loopback addresses use
    /// the local loopback trusted path, and remote endpoints default to <see cref="LoginTrustMode.Pinned"/>
    /// with no saved pin (pin entry required).
    /// </summary>
    public LoginTrustMode? TrustMode { get; init; }

    /// <summary>An owner-provided 64 lower-case hex fingerprint used for the exact login endpoint, or blank.</summary>
    public string Pin { get; init; } = string.Empty;

    /// <summary>The owner-only pin store file path, or blank for an in-memory store.</summary>
    public string PinStorePath { get; init; } = string.Empty;

    /// <summary>Receives the presented fingerprint and returns the owner-entered 64 hex digits, or null to cancel.</summary>
    public Func<LoginPinRequest, string?>? PinEntry { get; init; }

    /// <summary>How long connecting to and completing the login TLS handshake may take, in seconds.</summary>
    public int LoginTimeoutSeconds { get; init; } = 10;
}
