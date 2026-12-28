namespace CryBits.Client.Login;

/// <summary>The login endpoint and trust settings of one client.</summary>
public sealed record LoginOptions
{
    /// <summary>The server host name or literal address.</summary>
    public string Host { get; init; } = "127.0.0.1";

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

    /// <summary>Receives the presented fingerprint and returns the owner-entered 64 hex digits, or null to cancel.</summary>
    public Func<LoginPinRequest, string?>? PinEntry { get; init; }

    /// <summary>How long connecting to and completing the login TLS handshake may take, in seconds.</summary>
    public int LoginTimeoutSeconds { get; init; } = 10;
}
