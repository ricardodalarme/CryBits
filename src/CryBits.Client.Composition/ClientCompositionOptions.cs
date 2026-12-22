namespace CryBits.Client.Composition;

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
}
