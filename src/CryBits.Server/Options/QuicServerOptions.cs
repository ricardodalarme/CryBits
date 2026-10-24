namespace CryBits.Server.Options;

/// <summary>
/// QUIC listener settings for a dedicated server.
/// </summary>
/// <remarks>
/// The certificate password is supplied by configuration or the environment and is never rendered by
/// <see cref="ToString"/> or a validation message. A host with a loopback transport never reads these
/// values.
/// </remarks>
public sealed record QuicServerOptions
{
    /// <summary>The default ALPN identifier spoken by the CryBits protocol.</summary>
    public const string DefaultAlpn = "crybits/1";

    /// <summary>The host the listener binds to.</summary>
    public string ListenHost { get; init; } = "0.0.0.0";

    /// <summary>The UDP port the listener binds to. <c>0</c> asks the platform for an ephemeral port.</summary>
    public int ListenPort { get; init; } = 7777;

    /// <summary>The PEM or PKCS#12 certificate path, or <see langword="null"/>.</summary>
    public string? CertificatePath { get; init; }

    /// <summary>The certificate file password, or <see langword="null"/> when it is not protected.</summary>
    public string? CertificatePassword { get; init; }

    /// <summary>The certificate thumbprint in the local store, or <see langword="null"/>.</summary>
    public string? CertificateThumbprint { get; init; }

    /// <summary>The ALPN identifier the listener offers.</summary>
    public string Alpn { get; init; } = DefaultAlpn;

    /// <summary>How long an idle connection may stay open, in seconds.</summary>
    public int IdleTimeoutSeconds { get; init; } = 60;

    /// <summary>How many concurrent inbound bidirectional streams a peer may open.</summary>
    public int MaxBidirectionalStreams { get; init; } = 8;

    /// <summary>How long a graceful close waits for peers, in seconds.</summary>
    public int ShutdownDrainSeconds { get; init; } = 5;

    /// <inheritdoc />
    public override string ToString() =>
        $"{ListenHost}:{ListenPort} (alpn={Alpn}, certificatePassword=***)";
}
