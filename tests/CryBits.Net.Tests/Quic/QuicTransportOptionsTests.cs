using CryBits.Net.Abstractions;
using CryBits.Net.Channels;
using CryBits.Net.Quic;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// Guards the QUIC option surface against values the transport cannot honor.
/// </summary>
public sealed class QuicTransportOptionsTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(65_536)]
    public void ListenerPortOutsideTheValidRange_IsRejected(int port)
    {
        var options = ListenerOptions(listenPort: port);

        Assert.Throws<ArgumentOutOfRangeException>(options.ValidateForListener);
    }

    [Fact]
    public void ListenerEphemeralPort_IsAccepted()
    {
        var options = ListenerOptions(listenPort: 0);

        options.ValidateForListener();
    }

    [Fact]
    public void ClientEphemeralPort_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => QuicTransportOptions.ValidateConnectAddress(new TransportAddress("127.0.0.1", 0)));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void EmptyListenHost_IsRejected(string host)
    {
        var options = ListenerOptions(listenHost: host);

        Assert.Throws<ArgumentException>(options.ValidateForListener);
    }

    [Fact]
    public void HostNameListenHost_IsRejected()
    {
        var options = ListenerOptions(listenHost: "example.invalid");

        Assert.Throws<ArgumentException>(options.ValidateForListener);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyAlpn_IsRejected(string alpn)
    {
        var options = ListenerOptions(alpn: alpn);

        Assert.Throws<ArgumentException>(options.ValidateForListener);
    }

    [Fact]
    public void OverlongAlpn_IsRejected()
    {
        var options = ListenerOptions(alpn: new string('a', 256));

        Assert.Throws<ArgumentException>(options.ValidateForListener);
    }

    [Fact]
    public void NonPrintableAlpn_IsRejected()
    {
        var options = ListenerOptions(alpn: "crybits/\u0001");

        Assert.Throws<ArgumentException>(options.ValidateForListener);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65_536)]
    public void InvalidBidirectionalStreamLimit_IsRejected(int limit)
    {
        var options = ListenerOptions(maxBidirectionalStreams: limit);

        Assert.Throws<ArgumentOutOfRangeException>(options.ValidateForListener);
    }

    [Fact]
    public void FewerThanThreeBidirectionalStreams_AreRejected()
    {
        var options = ListenerOptions(maxBidirectionalStreams: 2);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(options.ValidateForListener);

        Assert.Contains("control, commands, and snapshots", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EnableDatagrams_IsRejectedWhileTheRuntimeCannotCarryThem()
    {
        var options = ListenerOptions(enableDatagrams: true);

        var exception = Assert.Throws<ArgumentException>(options.ValidateForListener);

        Assert.False(new QuicTransportOptions().EnableDatagrams);
        Assert.Contains("datagram", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65_536)]
    public void InvalidUnidirectionalStreamLimit_IsRejected(int limit)
    {
        var options = ListenerOptions(maxUnidirectionalStreams: limit);

        Assert.Throws<ArgumentOutOfRangeException>(options.ValidateForListener);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(86_401)]
    public void InvalidIdleTimeout_IsRejected(int seconds)
    {
        var options = ListenerOptions(idleTimeoutSeconds: seconds);

        Assert.Throws<ArgumentOutOfRangeException>(options.ValidateForListener);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3_601)]
    public void InvalidHandshakeTimeout_IsRejected(int seconds)
    {
        var options = ListenerOptions(handshakeTimeoutSeconds: seconds);

        Assert.Throws<ArgumentOutOfRangeException>(options.ValidateForListener);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65_536)]
    public void InvalidDatagramFrameSize_IsRejected(int size)
    {
        var options = ListenerOptions(maxDatagramFrameSize: size);

        Assert.Throws<ArgumentOutOfRangeException>(options.ValidateForListener);
    }

    [Fact]
    public void MissingCertificate_IsRejected()
    {
        var options = ListenerOptions(certificatePath: null);

        Assert.Throws<ArgumentException>(options.ValidateForListener);
    }

    [Fact]
    public void AmbiguousCertificateSource_IsRejected()
    {
        var options = ListenerOptions(certificateThumbprint: new string('A', 40));

        Assert.Throws<ArgumentException>(options.ValidateForListener);
    }

    [Fact]
    public void MalformedCertificateThumbprint_IsRejected()
    {
        var options = ListenerOptions(certificatePath: null, certificateThumbprint: "not-hex");

        Assert.Throws<ArgumentException>(options.ValidateForListener);
    }

    [Fact]
    public void MalformedPinnedFingerprint_IsRejected()
    {
        var options = ListenerOptions(pinnedServerFingerprint: "not-hex");

        Assert.Throws<ArgumentException>(options.ValidateForListener);
    }

    [Fact]
    public void ZeroQueueCapacity_IsRejected()
    {
        var options = ListenerOptions(controlQueue: new ChannelQueueOptions(0, BackpressurePolicy.Await));

        Assert.Throws<ArgumentOutOfRangeException>(options.ValidateForListener);
    }

    [Fact]
    public void ToString_DoesNotExposeTheCertificatePasswordOrPin()
    {
        const string password = "super-secret-password";
        const string pin = "00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF";

        var options = ListenerOptions(certificatePassword: password, pinnedServerFingerprint: pin);

        var text = options.ToString();

        Assert.DoesNotContain(password, text, StringComparison.Ordinal);
        Assert.DoesNotContain(pin, text, StringComparison.Ordinal);
        Assert.Contains("<pinned>", text, StringComparison.Ordinal);
        Assert.Contains("<file>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void For_UnknownChannel_Throws()
    {
        var options = new QuicTransportOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.For((ChannelKind)99));
    }

    [Fact]
    public void DefaultAlpn_IsTheCryBitsIdentifier()
    {
        Assert.Equal("crybits/1", QuicTransportOptions.DefaultAlpn);
        Assert.Equal("crybits/1", new QuicTransportOptions().Alpn);
    }

    private static QuicTransportOptions ListenerOptions(
        string listenHost = "127.0.0.1",
        int listenPort = 0,
        string? certificatePath = "server.pfx",
        string? certificatePassword = null,
        string? certificateThumbprint = null,
        string alpn = QuicTransportOptions.DefaultAlpn,
        int maxBidirectionalStreams = 8,
        int maxUnidirectionalStreams = 8,
        int idleTimeoutSeconds = 30,
        int handshakeTimeoutSeconds = 10,
        int maxDatagramFrameSize = 1200,
        string? pinnedServerFingerprint = null,
        ChannelQueueOptions? controlQueue = null,
        bool enableDatagrams = false) => new()
        {
            ListenHost = listenHost,
            ListenPort = listenPort,
            CertificatePath = certificatePath,
            CertificatePassword = certificatePassword,
            CertificateThumbprint = certificateThumbprint,
            Alpn = alpn,
            EnableDatagrams = enableDatagrams,
            MaxBidirectionalStreams = maxBidirectionalStreams,
            MaxUnidirectionalStreams = maxUnidirectionalStreams,
            IdleTimeoutSeconds = idleTimeoutSeconds,
            HandshakeTimeoutSeconds = handshakeTimeoutSeconds,
            MaxDatagramFrameSize = maxDatagramFrameSize,
            PinnedServerFingerprint = pinnedServerFingerprint,
            ControlQueue = controlQueue ?? ChannelQueueOptions.Default,
        };
}
