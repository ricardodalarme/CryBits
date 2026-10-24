using CryBits.Net.Abstractions;
using CryBits.Net.Channels;
using System.Net;

namespace CryBits.Net.Quic;

/// <summary>
/// The configuration of a QUIC listener or client.
/// </summary>
/// <remarks>
/// <para>
/// Secrets are supplied through configuration or the environment and are never rendered by
/// <see cref="ToString"/>, validation messages, or transport errors. In particular
/// <see cref="CertificatePassword"/> is only handed to the certificate loader.
/// </para>
/// <para>
/// Every channel owns its own bounded outbound queue, so a saturated bulk transfer cannot consume the
/// capacity reserved for control traffic. Snapshot sends are the one exception: they are coalesced into
/// a single pending slot rather than queued, because a snapshot is state that a newer snapshot replaces.
/// </para>
/// <para>
/// <see cref="System.Net.Quic"/> does not expose MsQuic transport statistics, so
/// <see cref="Abstractions.ConnectionMetrics.RoundTripMilliseconds"/> and
/// <see cref="Abstractions.ConnectionMetrics.JitterMilliseconds"/> are always zero. The transport does
/// not synthesize an estimate from a local clock, and datagram options are reserved rather than
/// functional: <see cref="EnableDatagrams"/> must stay <see langword="false"/>.
/// </para>
/// </remarks>
public sealed class QuicTransportOptions
{
    /// <summary>The default ALPN identifier spoken by the CryBits protocol.</summary>
    public const string DefaultAlpn = "crybits/1";

    /// <summary>
    /// The number of bidirectional streams one session needs: control, commands, and snapshots.
    /// </summary>
    public const int RequiredBidirectionalStreams = 3;

    private const int MaxAlpnLength = 255;
    private const int MaxStreamCount = 65_535;
    private const int MaxTimeoutSeconds = 86_400;
    private const int MaxHandshakeTimeoutSeconds = 3_600;
    private const int MaxShutdownDrainSeconds = 3_600;
    private const int MaxDatagramFrameSizeBytes = 65_535;

    /// <summary>The host the listener binds to.</summary>
    /// <remarks>
    /// Listeners accept a literal IP address, <c>*</c>, <c>+</c>, or <c>localhost</c>. Host names are
    /// not resolved for listening because the bound address must be known synchronously at startup.
    /// </remarks>
    public string ListenHost { get; init; } = "0.0.0.0";

    /// <summary>The UDP port the listener binds to. <c>0</c> asks the platform for an ephemeral port.</summary>
    public int ListenPort { get; init; } = 7777;

    /// <summary>The certificate file the listener presents, or <see langword="null"/>.</summary>
    /// <remarks>
    /// A PEM file holding the certificate and its private key is preferred on every platform because the
    /// key never enters an OS keystore. A PKCS#12 file is also accepted. Exactly one of
    /// <see cref="CertificatePath"/> and <see cref="CertificateThumbprint"/> is required for a listener.
    /// </remarks>
    public string? CertificatePath { get; init; }

    /// <summary>The password of the certificate file, or <see langword="null"/> when it is not protected.</summary>
    /// <remarks>
    /// It protects a PKCS#12 file or an encrypted PEM private key. This value is never logged and is never
    /// part of an exception message.
    /// </remarks>
    public string? CertificatePassword { get; init; }

    /// <summary>
    /// The SHA-1 or SHA-256 thumbprint of a certificate in the local <c>My</c> store, or
    /// <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// Exactly one of <see cref="CertificatePath"/> and <see cref="CertificateThumbprint"/> is required
    /// for a listener. Separators (<c>:</c>, <c>-</c>, and whitespace) are ignored.
    /// </remarks>
    public string? CertificateThumbprint { get; init; }

    /// <summary>The ALPN identifier offered by the endpoint.</summary>
    public string Alpn { get; init; } = DefaultAlpn;

    /// <summary>Whether the endpoint asks for QUIC datagrams for snapshot traffic.</summary>
    /// <remarks>
    /// <para>
    /// Reserved and validated, not functional. <see cref="System.Net.Quic"/> does not expose the MsQuic
    /// datagram API on any supported platform, so snapshots travel on a reliable ordered stream that
    /// coalesces a newer snapshot over the pending one.
    /// </para>
    /// <para>
    /// The transport refuses to accept an option it cannot honor: setting this to <see langword="true"/>
    /// fails validation with a structured error instead of silently doing nothing.
    /// </para>
    /// </remarks>
    public bool EnableDatagrams { get; init; }

    /// <summary>How many concurrent inbound bidirectional streams the peer may open.</summary>
    public int MaxBidirectionalStreams { get; init; } = 8;

    /// <summary>How many concurrent inbound unidirectional streams the peer may open.</summary>
    public int MaxUnidirectionalStreams { get; init; } = 8;

    /// <summary>How long an idle connection is kept open, in seconds.</summary>
    public int IdleTimeoutSeconds { get; init; } = 30;

    /// <summary>How long the QUIC handshake may take, in seconds.</summary>
    public int HandshakeTimeoutSeconds { get; init; } = 10;

    /// <summary>The largest datagram frame the endpoint accepts, in bytes.</summary>
    /// <remarks>
    /// Reserved and validated only. The option is part of the transport contract for a future datagram
    /// transport; this transport carries every channel on streams, so the value never affects framing.
    /// </remarks>
    public int MaxDatagramFrameSize { get; init; } = 1200;

    /// <summary>The lowercase or uppercase hex SHA-256 fingerprint of the server certificate to pin.</summary>
    /// <remarks>
    /// A client with a pinned fingerprint accepts exactly that certificate even when its chain is not
    /// trusted, which is how self-signed deployments are authenticated. Separators (<c>:</c>, <c>-</c>,
    /// and whitespace) are ignored.
    /// </remarks>
    public string? PinnedServerFingerprint { get; init; }

    /// <summary>How long a graceful shutdown waits for sessions to drain, in seconds.</summary>
    public int ShutdownDrainSeconds { get; init; } = 5;

    /// <summary>
    /// Adds optional protocol-aware validation after the transport's routing-channel check.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The transport always enforces <see cref="QuicFrameChannelPolicy"/> first: a payload whose frame
    /// channel byte differs from <see cref="SendOptions.Channel"/> is rejected before it is queued. A
    /// callback cannot disable that check.
    /// </para>
    /// <para>
    /// The frame channel byte is only a routing hint. The protocol layer remains the authority on a
    /// message's declared channel through <c>MessageChannels.Of(id)</c>; a protocol-aware callback may
    /// add that check here.
    /// </para>
    /// </remarks>
    public Func<ChannelKind, ReadOnlyMemory<byte>, TransportError?>? FrameValidator { get; init; }

    /// <summary>The bounded outbound queue of the control channel.</summary>
    public ChannelQueueOptions ControlQueue { get; init; } = ChannelQueueOptions.Default;

    /// <summary>The bounded outbound queue of the commands channel.</summary>
    public ChannelQueueOptions CommandsQueue { get; init; } = ChannelQueueOptions.Default;

    /// <summary>The bounded outbound queue of the bulk channel.</summary>
    public ChannelQueueOptions BulkQueue { get; init; } = ChannelQueueOptions.Default;

    /// <summary>The bounded inbound queue of the snapshot channel.</summary>
    /// <remarks>
    /// Outbound snapshots are coalesced into a single pending slot, so this capacity bounds the queue of
    /// snapshots an application has not read yet. It does not create an outbound backlog.
    /// </remarks>
    public ChannelQueueOptions SnapshotsQueue { get; init; } = ChannelQueueOptions.Default;

    /// <summary>Returns the queue settings configured for <paramref name="channel"/>.</summary>
    /// <param name="channel">The channel to look up.</param>
    /// <returns>The channel's bounded queue settings.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="channel"/> is not a defined channel.</exception>
    public ChannelQueueOptions For(ChannelKind channel) => channel switch
    {
        ChannelKind.Control => ControlQueue,
        ChannelKind.Commands => CommandsQueue,
        ChannelKind.Bulk => BulkQueue,
        ChannelKind.Snapshots => SnapshotsQueue,
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "The channel is not defined."),
    };

    /// <summary>Validates every option a listener needs before it binds.</summary>
    /// <exception cref="ArgumentException">A setting is missing or not usable by a listener.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A numeric setting is out of range.</exception>
    public void ValidateForListener()
    {
        ValidateCommon();

        if (string.IsNullOrWhiteSpace(ListenHost))
        {
            throw new ArgumentException("A listener requires a listen host.", nameof(ListenHost));
        }

        if (!IsLiteralListenHost(ListenHost))
        {
            throw new ArgumentException(
                "The listen host must be a literal IP address, '*', '+', or 'localhost'.",
                nameof(ListenHost));
        }

        ValidatePort(ListenPort, allowEphemeral: true, nameof(ListenPort));

        var hasPath = !string.IsNullOrWhiteSpace(CertificatePath);
        var hasThumbprint = !string.IsNullOrWhiteSpace(CertificateThumbprint);

        if (hasPath == hasThumbprint)
        {
            throw new ArgumentException(
                "A listener requires exactly one of a certificate path or a certificate thumbprint.");
        }

        if (hasThumbprint && !QuicCertificate.TryNormalizeThumbprint(CertificateThumbprint, out _))
        {
            throw new ArgumentException(
                "The certificate thumbprint must be a 40- or 64-character hexadecimal value.",
                nameof(CertificateThumbprint));
        }

        if (hasThumbprint && !string.IsNullOrWhiteSpace(CertificatePassword))
        {
            throw new ArgumentException(
                "A certificate password is only valid with a certificate path.",
                nameof(CertificatePassword));
        }
    }

    /// <summary>Validates every option a client needs before it connects.</summary>
    /// <exception cref="ArgumentException">A setting is missing or not usable by a client.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A numeric setting is out of range.</exception>
    public void ValidateForClient()
    {
        ValidateCommon();

        if (!string.IsNullOrWhiteSpace(CertificatePassword) && string.IsNullOrWhiteSpace(CertificatePath))
        {
            throw new ArgumentException("A certificate password requires a certificate path.", nameof(CertificatePassword));
        }
    }

    /// <summary>Validates the address a client is asked to connect to.</summary>
    /// <param name="address">The requested peer address.</param>
    /// <exception cref="ArgumentException">The host is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The port is out of range.</exception>
    public static void ValidateConnectAddress(TransportAddress address)
    {
        if (string.IsNullOrWhiteSpace(address.Host))
        {
            throw new ArgumentException("A connect address requires a host.", nameof(address));
        }

        ValidatePort(address.Port, allowEphemeral: false, nameof(address));
    }

    /// <inheritdoc />
    /// <remarks>The password and the pinned fingerprint are deliberately absent.</remarks>
    public override string ToString()
    {
        var certificate = !string.IsNullOrWhiteSpace(CertificatePath)
            ? "<file>"
            : !string.IsNullOrWhiteSpace(CertificateThumbprint) ? "<store>" : "<none>";

        var pinning = string.IsNullOrWhiteSpace(PinnedServerFingerprint) ? "<none>" : "<pinned>";

        return $"{nameof(QuicTransportOptions)} {{ ListenHost = {ListenHost}, ListenPort = {ListenPort}, " +
            $"Alpn = {Alpn}, Certificate = {certificate}, Pinning = {pinning}, " +
            $"Datagrams = {EnableDatagrams}, Streams = {MaxBidirectionalStreams}/{MaxUnidirectionalStreams} }}";
    }

    private void ValidateCommon()
    {
        if (string.IsNullOrWhiteSpace(Alpn))
        {
            throw new ArgumentException("ALPN must not be empty.", nameof(Alpn));
        }

        if (Alpn.Length > MaxAlpnLength)
        {
            throw new ArgumentException("ALPN must not exceed 255 characters.", nameof(Alpn));
        }

        foreach (var character in Alpn)
        {
            if (character is < ' ' or > '~')
            {
                throw new ArgumentException("ALPN must contain printable ASCII characters only.", nameof(Alpn));
            }
        }

        ValidateStreamLimit(MaxBidirectionalStreams, nameof(MaxBidirectionalStreams));
        ValidateStreamLimit(MaxUnidirectionalStreams, nameof(MaxUnidirectionalStreams));

        if (MaxBidirectionalStreams < RequiredBidirectionalStreams)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxBidirectionalStreams),
                MaxBidirectionalStreams,
                $"QUIC requires at least {RequiredBidirectionalStreams} bidirectional streams: control, commands, and snapshots.");
        }

        if (EnableDatagrams)
        {
            throw new ArgumentException(
                $"{QuicTransportCapabilities.DatagramsUnavailableReason} " +
                "Set EnableDatagrams to false and send snapshots with DeliveryMode.ReliableOrdered.",
                nameof(EnableDatagrams));
        }
        ValidateSeconds(IdleTimeoutSeconds, 1, MaxTimeoutSeconds, nameof(IdleTimeoutSeconds));
        ValidateSeconds(HandshakeTimeoutSeconds, 1, MaxHandshakeTimeoutSeconds, nameof(HandshakeTimeoutSeconds));
        ValidateSeconds(ShutdownDrainSeconds, 0, MaxShutdownDrainSeconds, nameof(ShutdownDrainSeconds));
        ValidateRange(MaxDatagramFrameSize, 1, MaxDatagramFrameSizeBytes, nameof(MaxDatagramFrameSize), "bytes");

        if (!QuicCertificate.TryNormalizeSha256Fingerprint(PinnedServerFingerprint, out _) &&
            !string.IsNullOrWhiteSpace(PinnedServerFingerprint))
        {
            throw new ArgumentException(
                "The pinned server fingerprint must be a 64-character hexadecimal SHA-256 value.",
                nameof(PinnedServerFingerprint));
        }

        foreach (var channel in (ReadOnlySpan<ChannelKind>)
                 [ChannelKind.Control, ChannelKind.Commands, ChannelKind.Bulk, ChannelKind.Snapshots])
        {
            if (For(channel).Capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    channel.ToString(),
                    For(channel).Capacity,
                    "A channel queue capacity must be positive.");
            }
        }
    }

    private static void ValidatePort(int port, bool allowEphemeral, string name)
    {
        var minimum = allowEphemeral ? 0 : 1;

        if (port < minimum || port > 65_535)
        {
            throw new ArgumentOutOfRangeException(
                name,
                port,
                allowEphemeral ? "A port must be between 0 and 65535." : "A port must be between 1 and 65535.");
        }
    }

    private static void ValidateStreamLimit(int value, string name)
    {
        if (value is < 1 or > MaxStreamCount)
        {
            throw new ArgumentOutOfRangeException(name, value, "A stream limit must be between 1 and 65535.");
        }
    }

    private static void ValidateSeconds(int value, int minimum, int maximum, string name) =>
        ValidateRange(value, minimum, maximum, name, "seconds");

    private static void ValidateRange(int value, int minimum, int maximum, string name, string unit)
    {
        if (value < minimum || value > maximum)
        {
            throw new ArgumentOutOfRangeException(
                name,
                value,
                $"The value must be between {minimum} and {maximum} {unit}.");
        }
    }

    private static bool IsLiteralListenHost(string host) =>
        host is "*" or "+" or "localhost" || IPAddress.TryParse(host, out _);
}
