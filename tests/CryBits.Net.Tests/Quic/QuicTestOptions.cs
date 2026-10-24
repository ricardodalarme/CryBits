using CryBits.Net.Channels;
using CryBits.Net.Quic;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// Builds complete QUIC option sets for the integration tests.
/// </summary>
internal static class QuicTestOptions
{
    /// <summary>Builds a listener bound to loopback with the test certificate.</summary>
    public static QuicTransportOptions Listener(
        QuicTestCertificate certificate,
        int port = 0,
        string alpn = QuicTransportOptions.DefaultAlpn,
        int maxBidirectionalStreams = 8,
        int maxUnidirectionalStreams = 8,
        ChannelQueueOptions? controlQueue = null,
        ChannelQueueOptions? bulkQueue = null,
        ChannelQueueOptions? snapshotsQueue = null,
        int handshakeTimeoutSeconds = 5,
        string? certificatePath = null,
        string listenHost = "127.0.0.1") => new()
        {
            ListenHost = listenHost,
            ListenPort = port,
            CertificatePath = certificatePath ?? certificate.PemPath,
            CertificatePassword = null,
            Alpn = alpn,
            MaxBidirectionalStreams = maxBidirectionalStreams,
            MaxUnidirectionalStreams = maxUnidirectionalStreams,
            IdleTimeoutSeconds = 15,
            HandshakeTimeoutSeconds = handshakeTimeoutSeconds,
            ShutdownDrainSeconds = 0,
            ControlQueue = controlQueue ?? ChannelQueueOptions.Default,
            BulkQueue = bulkQueue ?? ChannelQueueOptions.Default,
            SnapshotsQueue = snapshotsQueue ?? ChannelQueueOptions.Default,
        };

    /// <summary>Builds a client that pins the test certificate.</summary>
    public static QuicTransportOptions Client(
        QuicTestCertificate certificate,
        string alpn = QuicTransportOptions.DefaultAlpn,
        string? pinnedFingerprint = null,
        ChannelQueueOptions? controlQueue = null,
        ChannelQueueOptions? bulkQueue = null,
        int handshakeTimeoutSeconds = 5) => new()
        {
            Alpn = alpn,
            PinnedServerFingerprint = pinnedFingerprint ?? certificate.Fingerprint,
            IdleTimeoutSeconds = 15,
            HandshakeTimeoutSeconds = handshakeTimeoutSeconds,
            ControlQueue = controlQueue ?? ChannelQueueOptions.Default,
            BulkQueue = bulkQueue ?? ChannelQueueOptions.Default,
        };
}
