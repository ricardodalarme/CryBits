namespace CryBits.Client.Composition;

/// <summary>
/// Typed configuration of the client composition root.
/// </summary>
/// <remarks>
/// <para>
/// Every value is supplied by configuration or the command line; nothing here has a static locator or a
/// mutable global. The root is split into the sections a deployment configures independently: the QUIC
/// connection, the content service, the user interface, audio, and the host timing budget.
/// </para>
/// <para>
/// The client is either <b>online</b> (the default) or <b>offline</b>. An online client must name a
/// content service, a server endpoint, and a trust decision for the server certificate; an offline client
/// composes the embedded server and reads its content from local bundles, so it requires none of them.
/// </para>
/// </remarks>
public sealed record ClientCompositionOptions
{
    /// <summary>The configuration section the host binds by default.</summary>
    public const string SectionName = "Client";

    /// <summary>Whether the client composes an embedded server instead of QUIC.</summary>
    public bool Offline { get; init; }

    /// <summary>The outbound QUIC connection.</summary>
    public ClientConnectionOptions Connection { get; init; } = new();

    /// <summary>The content service and the local content cache.</summary>
    public ClientContentOptions Content { get; init; } = new();

    /// <summary>The Avalonia shell.</summary>
    public ClientShellOptions Shell { get; init; } = new();

    /// <summary>The audio device.</summary>
    public ClientAudioOptions Audio { get; init; } = new();

    /// <summary>The host loop and shutdown budget.</summary>
    public ClientHostOptions Host { get; init; } = new();
}

/// <summary>
/// The outbound server connection.
/// </summary>
/// <remarks>
/// The certificate trust decision is explicit: a client pins the SHA-256 fingerprint of the server
/// certificate. A deployment that trusts a public chain can also supply a PEM path, but never both, because
/// two trust decisions would make the effective one depend on evaluation order.
/// </remarks>
public sealed record ClientConnectionOptions
{
    /// <summary>The server host name or literal address.</summary>
    public string Host { get; init; } = "127.0.0.1";

    /// <summary>The server UDP port.</summary>
    public int Port { get; init; } = 7777;

    /// <summary>The human-readable client build string sent in <c>ClientHello</c>.</summary>
    public string ClientVersion { get; init; } = "crybits-client/1";

    /// <summary>The zone identity to report in <c>ZoneReady</c>, or empty to derive it.</summary>
    /// <remarks>
    /// Protocol v1 does not tell the client its zone before <c>ZoneReady</c>, so an online deployment
    /// configures the zone it is entering. An offline host supplies the zone of its embedded world.
    /// </remarks>
    public Guid ZoneId { get; init; }

    /// <summary>The lowercase hexadecimal SHA-256 fingerprint of the server certificate to pin.</summary>
    public string? ServerCertificateFingerprint { get; init; }
    /// <summary>A PEM or PKCS#12 server certificate path to trust instead of a pin.</summary>
    public string? ServerCertificatePath { get; init; }

    /// <summary>The password of <see cref="ServerCertificatePath"/>, or <see langword="null"/>.</summary>
    public string? ServerCertificatePassword { get; init; }

    /// <summary>How long the QUIC handshake may take, in seconds.</summary>
    public int HandshakeTimeoutSeconds { get; init; } = 10;

    /// <summary>How long the protocol handshake may take, in milliseconds.</summary>
    public long ProtocolHandshakeTimeoutMilliseconds { get; init; } = 15_000;

    /// <summary>Returns whether a certificate trust decision was configured.</summary>
    public bool HasTrustDecision =>
        !string.IsNullOrWhiteSpace(ServerCertificateFingerprint)
        || !string.IsNullOrWhiteSpace(ServerCertificatePath);
}

/// <summary>
/// The content service and the local content cache.
/// </summary>
/// <remarks>
/// <see cref="Address"/> and <see cref="Token"/> are required online. The token is a bearer credential and
/// is never logged, echoed, or included in a validation message.
/// </remarks>
public sealed record ClientContentOptions
{
    /// <summary>The content service gRPC endpoint, such as <c>https://content.example:5180</c>.</summary>
    public string Address { get; init; } = "";

    /// <summary>The bearer token the content service requires.</summary>
    public string Token { get; init; } = "";

    /// <summary>A file the bearer token is read from, or <see langword="null"/>.</summary>
    /// <remarks>
    /// The file wins over <see cref="Token"/> so a deployment can mount the secret instead of putting it in
    /// the process arguments. The file is read once during startup and is never logged.
    /// </remarks>
    public string? TokenFile { get; init; }

    /// <summary>The directory the file-backed content store writes under.</summary>
    public string CacheDirectory { get; init; } = "content-cache";

    /// <summary>The in-memory cache budget in bytes.</summary>
    public long ByteBudget { get; init; } = 64L * 1024 * 1024;

    /// <summary>The revision to load, or <see cref="CryBits.Core.Ids.ContentRevision.Empty"/> for live.</summary>
    public string Revision { get; init; } = "";

    /// <summary>A local content bundle an offline host loads instead of a service, or <see langword="null"/>.</summary>
    public string? OfflineBundlePath { get; init; }

    /// <summary>The schema hash identity the runtime accepts, in lowercase hexadecimal.</summary>
    /// <remarks>
    /// A bundle is rejected when its schema identity differs, which turns a mixed-version deployment into a
    /// startup failure instead of a decode failure mid-session.
    /// </remarks>
    public string SchemaHash { get; init; } = "";

    /// <summary>Whether a content service is configured.</summary>
    public bool HasService => !string.IsNullOrWhiteSpace(Address);
}

/// <summary>
/// The Avalonia shell.
/// </summary>
public sealed record ClientShellOptions
{
    /// <summary>The name shown in the shell title bar.</summary>
    public string ApplicationName { get; init; } = "CryBits";

    /// <summary>The maximum number of chat lines retained by the game screen.</summary>
    public int ChatHistoryLimit { get; init; } = 128;

    /// <summary>How many frames a toast remains visible.</summary>
    /// <remarks>
    /// The value is recorded and exposed by the host options. The W8-G game view model currently owns its
    /// own constant, so this value is descriptive until that seam is replaced; see the W8-H report.
    /// </remarks>
    public int ToastLifetimeFrames { get; init; } = 120;

    /// <summary>Whether the host starts the Avalonia window.</summary>
    public bool ShowWindow { get; init; } = true;
}

/// <summary>
/// The audio device.
/// </summary>
public sealed record ClientAudioOptions
{
    /// <summary>Whether an audio backend is created at all.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>The master volume in <c>0..1</c>.</summary>
    public float MasterVolume { get; init; } = 1f;

    /// <summary>The fixed sound-channel budget.</summary>
    public int ChannelCapacity { get; init; } = 32;

    /// <summary>The directory streamed music is spooled to, or <see langword="null"/> for the default.</summary>
    public string? MusicDirectory { get; init; }
}

/// <summary>
/// The host loop and shutdown budget.
/// </summary>
public sealed record ClientHostOptions
{
    /// <summary>How long a graceful shutdown may wait, in seconds.</summary>
    public int ShutdownTimeoutSeconds { get; init; } = 15;

    /// <summary>The target frame interval of the client loop, in milliseconds.</summary>
    public int FrameIntervalMilliseconds { get; init; } = 16;

    /// <summary>Whether the host runs without a window (headless verification).</summary>
    public bool Headless { get; init; }

    /// <summary>The maximum number of frames the shutdown drain allows the runtime.</summary>
    public int ShutdownDrainFrames { get; init; } = 2;
}
