// System.Net.Quic is annotated with OS platform support; these tests probe IsSupported instead.
#pragma warning disable CA1416

using CryBits.Net.Abstractions;
using CryBits.Net.Channels;
using CryBits.Net.Quic;
using System.Buffers.Binary;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Security.Authentication;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// End-to-end coverage of the QUIC listener, client, streams, lifecycle, and metrics.
/// </summary>
/// <remarks>
/// The tests skip with <see cref="QuicTestEnvironment.UnsupportedReason"/> when the platform does not
/// ship MsQuic. They are never silently green: the reason is reported by the test runner.
/// </remarks>
public sealed class QuicSessionIntegrationTests
{
    private static readonly SendOptions Control = new(ChannelKind.Control, DeliveryMode.ReliableOrdered);
    private static readonly SendOptions Commands = new(ChannelKind.Commands, DeliveryMode.ReliableOrdered);
    private static readonly SendOptions Bulk = new(ChannelKind.Bulk, DeliveryMode.ReliableOrdered);
    private static readonly SendOptions Snapshots = new(ChannelKind.Snapshots, DeliveryMode.ReliableOrdered);

    [Fact]
    public async Task Connect_AndAccept_CreateDistinctSessions()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();

        Assert.False(fixture.ClientSession.Id.IsEmpty);
        Assert.False(fixture.ServerSession.Id.IsEmpty);
        Assert.NotEqual(fixture.ClientSession.Id, fixture.ServerSession.Id);
        Assert.Equal(fixture.ClientSession.Id, fixture.ClientSession.Id);
        Assert.Null(fixture.ClientSession.CloseReason);
        Assert.Null(fixture.ServerSession.CloseReason);
    }

    [Fact]
    public async Task ControlAndCommands_RoundTripInBothDirections()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        var cancellationToken = TestContext.Current.CancellationToken;

        var controlPayload = FramePayload(ChannelKind.Control, 1);
        await fixture.ClientSession.SendAsync(controlPayload, Control, cancellationToken);
        var serverControl = await ReceiveAsync(fixture.ServerSession);
        Assert.True(serverControl.Success);
        Assert.Equal(ChannelKind.Control, serverControl.Channel);
        Assert.Equal(controlPayload, serverControl.Payload.ToArray());

        var commandPayload = FramePayload(ChannelKind.Commands, 2);
        await fixture.ClientSession.SendAsync(commandPayload, Commands, cancellationToken);
        var serverCommand = await ReceiveAsync(fixture.ServerSession);
        Assert.True(serverCommand.Success);
        Assert.Equal(ChannelKind.Commands, serverCommand.Channel);
        Assert.Equal(commandPayload, serverCommand.Payload.ToArray());

        var response = FramePayload(ChannelKind.Control, 3);
        await fixture.ServerSession.SendAsync(response, Control, cancellationToken);
        var clientControl = await ReceiveAsync(fixture.ClientSession);
        Assert.True(clientControl.Success);
        Assert.Equal(ChannelKind.Control, clientControl.Channel);
        Assert.Equal(response, clientControl.Payload.ToArray());
    }

    [Fact]
    public async Task Bulk_UsesUnidirectionalStreamsInBothDirections()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        var cancellationToken = TestContext.Current.CancellationToken;
        var upload = FramePayload(ChannelKind.Bulk, 10, 128 * 1024);
        var download = FramePayload(ChannelKind.Bulk, 11, 128 * 1024);

        await fixture.ClientSession.SendAsync(upload, Bulk, cancellationToken);
        var serverBulk = await ReceiveAsync(fixture.ServerSession);
        Assert.True(serverBulk.Success);
        Assert.Equal(ChannelKind.Bulk, serverBulk.Channel);
        Assert.Equal(upload, serverBulk.Payload.ToArray());

        await fixture.ServerSession.SendAsync(download, Bulk, cancellationToken);
        var clientBulk = await ReceiveAsync(fixture.ClientSession);
        Assert.True(clientBulk.Success);
        Assert.Equal(ChannelKind.Bulk, clientBulk.Channel);
        Assert.Equal(download, clientBulk.Payload.ToArray());
    }

    [Fact]
    public async Task SnapshotChannel_RoundTripsOnAReliableOrderedStream()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        var payload = FramePayload(ChannelKind.Snapshots, 20, 4096);

        await fixture.ClientSession.SendAsync(payload, Snapshots, TestContext.Current.CancellationToken);

        var received = await ReceiveAsync(fixture.ServerSession);

        Assert.True(received.Success);
        Assert.Equal(ChannelKind.Snapshots, received.Channel);
        Assert.Equal(payload, received.Payload.ToArray());
    }

    [Fact]
    public async Task SnapshotChannel_RejectsUnreliableDeliveryAndStaysUsable()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        var cancellationToken = TestContext.Current.CancellationToken;

        foreach (var delivery in new[] { DeliveryMode.Unreliable, DeliveryMode.UnreliableSequenced })
        {
            var exception = await Assert.ThrowsAsync<TransportException>(
                async () => await fixture.ClientSession.SendAsync(
                    FramePayload(ChannelKind.Snapshots, 21),
                    new SendOptions(ChannelKind.Snapshots, delivery),
                    cancellationToken));

            Assert.Equal(TransportErrorCode.Unsupported, exception.TransportErrorValue.Code);
            Assert.Contains("ReliableOrdered", exception.Message, StringComparison.Ordinal);
        }

        // The rejection must not poison the channel: a reliable snapshot still travels.
        var payload = FramePayload(ChannelKind.Snapshots, 22, 512);
        await fixture.ClientSession.SendAsync(payload, Snapshots, cancellationToken);
        var received = await ReceiveAsync(fixture.ServerSession);

        Assert.True(received.Success);
        Assert.Equal(ChannelKind.Snapshots, received.Channel);
        Assert.Equal(payload, received.Payload.ToArray());
    }

    [Fact]
    public async Task SnapshotChannel_CoalescesInsteadOfQueueingABacklog()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync(
            configureListener: material => QuicTestOptions.Listener(
                material,
                snapshotsQueue: new ChannelQueueOptions(1, BackpressurePolicy.Await)));
        var cancellationToken = TestContext.Current.CancellationToken;

        // The server reads nothing while the client sends, so its inbound snapshot queue and the QUIC
        // window fill and the client's snapshot writer cannot drain its pending slot.
        const int count = 32;
        var payloadLength = 1024 * 1024;

        for (var sequence = 1; sequence <= count; sequence++)
        {
            await fixture.ClientSession.SendAsync(
                FramePayload(ChannelKind.Snapshots, sequence, payloadLength),
                Snapshots,
                cancellationToken);
        }

        var coalesced = fixture.ClientSession.Metrics.SnapshotsCoalesced;
        var received = await TestSessions.DrainAvailableAsync(fixture.ServerSession, idleMilliseconds: 1500);

        Assert.All(received, result => Assert.Equal(ChannelKind.Snapshots, result.Channel));

        var values = received.ConvertAll(result =>
            BinaryPrimitives.ReadInt32LittleEndian(
                result.Payload.Span[QuicFrameChannelPolicy.StreamHeaderLength..]));

        // Newest wins: the final snapshot always arrives last and an older snapshot never follows a
        // newer one. Every send was either written or replaced, so nothing is queued out of sight.
        Assert.Equal(count, values[^1]);
        Assert.Equal(values.Order(), values);
        Assert.Equal(count, received.Count + coalesced);

        // The paused reader guaranteed at least one replacement instead of a 32-frame backlog.
        Assert.True(coalesced > 0, "The snapshot channel queued a backlog instead of coalescing.");
    }

    [Fact]
    public async Task SessionCapabilities_ReportReliableSnapshots()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();

        Assert.False(fixture.ClientSession.Capabilities.SupportsUnreliableSnapshots);
        Assert.False(fixture.ClientSession.SupportsUnreliableSnapshots);
        Assert.False(fixture.ServerSession.SupportsUnreliableSnapshots);
        Assert.False(fixture.ClientSession.SupportsDatagrams);
    }

    [Fact]
    public async Task OversizeControlPayload_IsRejectedAtTheBoundary()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        var cancellationToken = TestContext.Current.CancellationToken;
        var largest = FramePayload(ChannelKind.Control, 0, 64 * 1024);

        Assert.Equal(QuicFrameChannelPolicy.StreamHeaderLength + (64 * 1024), largest.Length);
        await fixture.ClientSession.SendAsync(largest, Control, cancellationToken);

        var received = await ReceiveAsync(fixture.ServerSession);
        Assert.True(received.Success);
        Assert.Equal(largest.Length, received.Payload.Length);

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ClientSession.SendAsync(
                FramePayload(ChannelKind.Control, 0, (64 * 1024) + 1),
                Control,
                cancellationToken));

        Assert.Equal(TransportErrorCode.Malformed, exception.TransportErrorValue.Code);
    }

    [Fact]
    public async Task OversizeBulkPayload_IsRejectedAtTheBoundary()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        var cancellationToken = TestContext.Current.CancellationToken;
        var largest = FramePayload(ChannelKind.Bulk, 0, 1024 * 1024);

        Assert.Equal(QuicFrameChannelPolicy.StreamHeaderLength + (1024 * 1024), largest.Length);
        await fixture.ClientSession.SendAsync(largest, Bulk, cancellationToken);

        var received = await ReceiveAsync(fixture.ServerSession);
        Assert.True(received.Success);
        Assert.Equal(ChannelKind.Bulk, received.Channel);
        Assert.Equal(largest.Length, received.Payload.Length);

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ClientSession.SendAsync(
                FramePayload(ChannelKind.Bulk, 0, (1024 * 1024) + 1),
                Bulk,
                cancellationToken));

        Assert.Equal(TransportErrorCode.Malformed, exception.TransportErrorValue.Code);
    }

    [Fact]
    public async Task InboundFrameAboveTheCap_ClosesTheSessionWithProtocolError()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        using var certificate = QuicTestCertificate.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var listener = await QuicTransportListener.ListenAsync(
            QuicTestOptions.Listener(certificate),
            cancellationToken);

        await using var connection = await ConnectRawAsync(listener.LocalAddress, certificate);
        await using var control = await OpenTaggedStreamAsync(connection, ChannelKind.Control, cancellationToken);
        await using var commands = await OpenTaggedStreamAsync(connection, ChannelKind.Commands, cancellationToken);
        await using var snapshots = await OpenTaggedStreamAsync(connection, ChannelKind.Snapshots, cancellationToken);

        var server = (QuicSessionChannel)await listener.AcceptAsync(cancellationToken);

        Span<byte> lengthPrefix = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(
            lengthPrefix,
            (uint)(QuicFrameChannelPolicy.StreamHeaderLength + (64 * 1024) + 1));

        await control.WriteAsync(lengthPrefix.ToArray(), cancellationToken);

        await WaitUntilAsync(() => server.CloseReason is not null, TimeSpan.FromSeconds(10));

        Assert.Equal(TransportCloseReason.ProtocolError, server.CloseReason);
    }

    [Fact]
    public async Task AcceptSideHandshakeTimeout_MapsToTimeout()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        using var certificate = QuicTestCertificate.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var listener = await QuicTransportListener.ListenAsync(
            QuicTestOptions.Listener(certificate, handshakeTimeoutSeconds: 1),
            cancellationToken);

        await using var connection = await ConnectRawAsync(listener.LocalAddress, certificate);
        await using var control = await OpenTaggedStreamAsync(connection, ChannelKind.Control, cancellationToken);
        await using var commands = await OpenTaggedStreamAsync(connection, ChannelKind.Commands, cancellationToken);

        // The snapshot stream is deliberately never opened, so the server's deadline expires.
        var applicationCode = await ReadApplicationCloseCodeAsync(control);

        Assert.Equal(QuicErrorMapper.TimeoutCloseCode, applicationCode);
    }

    [Fact]
    public async Task ListenerShutdown_IsReportedAsAShutdownNotATimeout()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        using var certificate = QuicTestCertificate.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var listener = await QuicTransportListener.ListenAsync(
            QuicTestOptions.Listener(certificate, handshakeTimeoutSeconds: 30),
            cancellationToken);

        await using var connection = await ConnectRawAsync(listener.LocalAddress, certificate);
        await using var control = await OpenTaggedStreamAsync(connection, ChannelKind.Control, cancellationToken);

        var read = ReadApplicationCloseCodeAsync(control);
        await listener.ShutdownAsync(TimeSpan.Zero);
        var applicationCode = await read;

        Assert.Equal(QuicErrorMapper.ServerShutdownCloseCode, applicationCode);
        Assert.NotEqual(QuicErrorMapper.TimeoutCloseCode, applicationCode);
    }

    [Fact]
    public async Task WrongPinnedFingerprint_FailsWithoutCreatingASession()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        using var certificate = QuicTestCertificate.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var listener = await QuicTransportListener.ListenAsync(
            QuicTestOptions.Listener(certificate),
            cancellationToken);
        await using var client = new QuicTransportClient(
            QuicTestOptions.Client(certificate, pinnedFingerprint: new string('0', 64)));

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await client.ConnectAsync(listener.LocalAddress, cancellationToken));

        Assert.Equal(TransportErrorCode.Unsupported, exception.TransportErrorValue.Code);

        using var wait = new CancellationTokenSource(TimeSpan.FromMilliseconds(750));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await listener.AcceptAsync(wait.Token));
    }

    [Fact]
    public async Task WrongAlpn_FailsTheHandshake()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        using var certificate = QuicTestCertificate.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var listener = await QuicTransportListener.ListenAsync(
            QuicTestOptions.Listener(certificate, alpn: "crybits/2"),
            cancellationToken);
        await using var client = new QuicTransportClient(
            QuicTestOptions.Client(certificate, alpn: "crybits/1"));

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await client.ConnectAsync(listener.LocalAddress, cancellationToken));

        Assert.Contains(
            exception.TransportErrorValue.Code,
            new[] { TransportErrorCode.Unsupported, TransportErrorCode.Timeout, TransportErrorCode.Internal });
    }

    [Fact]
    public async Task RawQuicConnection_NegotiatesTls13()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        using var certificate = QuicTestCertificate.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var listener = await QuicTransportListener.ListenAsync(
            QuicTestOptions.Listener(certificate),
            cancellationToken);

        await using var connection = await ConnectRawAsync(listener.LocalAddress, certificate);

        // QUIC has no pre-TLS-1.3 mode, so the transport's TLS 1.3 check is the only acceptable outcome.
        Assert.Equal(SslProtocols.Tls13, connection.SslProtocol);
    }

    [Fact]
    public async Task Close_IsIdempotent_AndReceiveReportsClosed()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();

        await fixture.ClientSession.CloseAsync(TransportCloseReason.Normal);
        await fixture.ClientSession.CloseAsync(TransportCloseReason.Normal);

        var result = await ReceiveAsync(fixture.ClientSession);
        Assert.False(result.Success);
        Assert.Equal(TransportErrorCode.Closed, result.Error!.Value.Code);
        Assert.Equal(TransportCloseReason.Normal, fixture.ClientSession.CloseReason);
    }

    [Theory]
    [InlineData(TransportCloseReason.ServerShutdown)]
    [InlineData(TransportCloseReason.ProtocolError)]
    public async Task CloseReason_IsNeverAStaleNormal(TransportCloseReason reason)
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();

        await fixture.ServerSession.CloseAsync(reason);

        Assert.Equal(reason, fixture.ServerSession.CloseReason);

        var send = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ServerSession.SendAsync(
                FramePayload(ChannelKind.Control, 60),
                Control,
                TestContext.Current.CancellationToken));
        Assert.Equal(TransportErrorCode.Closed, send.TransportErrorValue.Code);
        Assert.Contains(reason.ToString(), send.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(TransportCloseReason.Normal.ToString(), send.Message, StringComparison.Ordinal);

        var receive = await ReceiveAsync(fixture.ServerSession);
        Assert.False(receive.Success);
        Assert.Equal(TransportErrorCode.Closed, receive.Error!.Value.Code);
        Assert.Contains(reason.ToString(), receive.Error.Value.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Close_WhileReceiveIsPending_CompletesTheReceive()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var pending = fixture.ClientSession.ReceiveAsync(wait.Token).AsTask();
        await fixture.ClientSession.CloseAsync(TransportCloseReason.Normal);

        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(result.Success);
        Assert.Equal(TransportErrorCode.Closed, result.Error!.Value.Code);
    }

    [Fact]
    public async Task GracefulShutdown_ClosesEstablishedSessions()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();

        await fixture.Listener.ShutdownAsync(TimeSpan.Zero);

        Assert.Equal(TransportCloseReason.ServerShutdown, fixture.ServerSession.CloseReason);

        var accept = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.Listener.AcceptAsync(TestContext.Current.CancellationToken));

        Assert.Equal(TransportErrorCode.Closed, accept.TransportErrorValue.Code);
    }

    [Fact]
    public async Task GracefulDrain_ReturnsBeforeTheDeadline_AndPreservesTheCloseReason()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();

        var shutdown = fixture.Listener.ShutdownAsync(TimeSpan.FromSeconds(30)).AsTask();
        await fixture.ServerSession.CloseAsync(TransportCloseReason.ProtocolError);

        // A 30-second drain must return as soon as the only session has closed, not wait it out.
        await shutdown.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(TransportCloseReason.ProtocolError, fixture.ServerSession.CloseReason);
    }

    [Fact]
    public async Task PeerProtocolClose_IsObservedAsAClosedReceive()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        await fixture.ServerSession.CloseAsync(TransportCloseReason.ProtocolError);

        var result = await ReceiveAsync(fixture.ClientSession);
        Assert.False(result.Success);
        Assert.Equal(TransportErrorCode.Closed, result.Error!.Value.Code);
    }

    [Fact]
    public async Task Metrics_RecordPayloadTrafficAndKeepRttUnsynthized()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        var cancellationToken = TestContext.Current.CancellationToken;
        var payload = FramePayload(ChannelKind.Control, 30, 4096);

        await fixture.ClientSession.SendAsync(payload, Control, cancellationToken);
        var received = await ReceiveAsync(fixture.ServerSession);
        Assert.True(received.Success);

        var sent = fixture.ClientSession.Metrics;
        var reader = fixture.ServerSession.Metrics;

        Assert.True(sent.BytesSent >= payload.Length);
        Assert.True(sent.PacketsSent >= 1);
        Assert.True(reader.BytesReceived >= payload.Length);
        Assert.True(reader.PacketsReceived >= 1);

        // System.Net.Quic does not expose RTT, jitter, or loss counters.
        Assert.Equal(0, sent.RoundTripMilliseconds);
        Assert.Equal(0, sent.JitterMilliseconds);
        Assert.Equal(0, sent.PacketsLost);
        Assert.Equal(0, reader.PacketsLost);
    }

    [Fact]
    public async Task PausedPeerReader_RaisesBackpressureInsteadOfBufferingUnboundedly()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        using var certificate = QuicTestCertificate.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        var listenerOptions = QuicTestOptions.Listener(
            certificate,
            bulkQueue: new ChannelQueueOptions(1, BackpressurePolicy.Reject));
        var clientOptions = QuicTestOptions.Client(
            certificate,
            bulkQueue: new ChannelQueueOptions(1, BackpressurePolicy.Reject));

        await using var fixture = await QuicTestFixture.CreateAsync(listenerOptions, clientOptions);
        var payload = FramePayload(ChannelKind.Bulk, 40, 256 * 1024);

        // The peer application never receives during this loop. Its inbound queue and the QUIC window
        // therefore stop draining, and the client's bounded queue must reject instead of growing.
        for (var attempt = 0; attempt < 128; attempt++)
        {
            try
            {
                await fixture.ClientSession.SendAsync(payload, Bulk, cancellationToken);
            }
            catch (TransportException exception) when (exception.TransportErrorValue.Code == TransportErrorCode.Backpressure)
            {
                return;
            }
        }

        Assert.Fail("The bounded bulk queue never reported backpressure.");
    }

    [Fact]
    public async Task RejectingFrameValidator_PreventsTheWrite()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        var expected = new TransportError(TransportErrorCode.Unsupported, "The declared channel does not match.");

        await using var fixture = await QuicTestFixture.CreateAsync(
            configureClient: material => new QuicTransportOptions
            {
                PinnedServerFingerprint = material.Fingerprint,
                IdleTimeoutSeconds = 15,
                HandshakeTimeoutSeconds = 5,
                FrameValidator = (_, _) => expected,
            });
        var cancellationToken = TestContext.Current.CancellationToken;

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ClientSession.SendAsync(
                FramePayload(ChannelKind.Control, 70),
                Control,
                cancellationToken));

        Assert.Equal(expected.Code, exception.TransportErrorValue.Code);
        Assert.Equal(expected.Message, exception.Message);

        var delivered = await TestSessions.DrainAvailableAsync(fixture.ServerSession, idleMilliseconds: 200);
        Assert.Empty(delivered);
        Assert.Equal(0, fixture.ServerSession.Metrics.BytesReceived);
    }

    [Fact]
    public async Task ThrowingFrameValidator_MapsToInternal()
    {
        QuicTestEnvironment.SkipIfUnsupported();


        await using var fixture = await QuicTestFixture.CreateAsync(
            configureClient: material => new QuicTransportOptions
            {
                PinnedServerFingerprint = material.Fingerprint,
                IdleTimeoutSeconds = 15,
                HandshakeTimeoutSeconds = 5,
                FrameValidator = (_, _) => throw new InvalidOperationException("validator exploded"),
            });

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ClientSession.SendAsync(
                FramePayload(ChannelKind.Control, 71),
                Control,
                TestContext.Current.CancellationToken));

        Assert.Equal(TransportErrorCode.Internal, exception.TransportErrorValue.Code);
    }

    [Fact]
    public async Task FrameValidator_CannotOverrideTheChannelPolicy()
    {
        QuicTestEnvironment.SkipIfUnsupported();


        await using var fixture = await QuicTestFixture.CreateAsync(
            configureClient: material => new QuicTransportOptions
            {
                PinnedServerFingerprint = material.Fingerprint,
                IdleTimeoutSeconds = 15,
                HandshakeTimeoutSeconds = 5,
                FrameValidator = (_, _) => null,
            });

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ClientSession.SendAsync(
                FramePayload(ChannelKind.Commands, 72),
                Control,
                TestContext.Current.CancellationToken));

        Assert.Equal(TransportErrorCode.Malformed, exception.TransportErrorValue.Code);
    }

    [Fact]
    public async Task MismatchedFrameChannel_IsRejectedBeforeWriting()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();
        var mismatched = FramePayload(ChannelKind.Commands, 50);

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ClientSession.SendAsync(
                mismatched,
                Control,
                TestContext.Current.CancellationToken));

        Assert.Equal(TransportErrorCode.Malformed, exception.TransportErrorValue.Code);
        Assert.Equal(0, fixture.ServerSession.Metrics.BytesReceived);
    }

    [Theory]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("localhost", "127.0.0.1")]
    [InlineData("0.0.0.0", "0.0.0.0")]
    public async Task ListenerLocalAddress_ReportsTheBoundEndpoint(string listenHost, string expectedAddress)
    {
        QuicTestEnvironment.SkipIfUnsupported();

        using var certificate = QuicTestCertificate.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var listener = await QuicTransportListener.ListenAsync(
            QuicTestOptions.Listener(certificate, listenHost: listenHost),
            cancellationToken);

        Assert.Equal(expectedAddress, listener.LocalAddress.Host);
        Assert.True(listener.LocalAddress.Port > 0);
        Assert.True(IPAddress.TryParse(listener.LocalAddress.Host, out _));
    }

    [Fact]
    public async Task ClientDisposeDuringConnect_LeavesNoOpenSession()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        using var certificate = QuicTestCertificate.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var listener = await QuicTransportListener.ListenAsync(
            QuicTestOptions.Listener(certificate),
            cancellationToken);
        var client = new QuicTransportClient(QuicTestOptions.Client(certificate));

        var connect = client.ConnectAsync(listener.LocalAddress, cancellationToken).AsTask();
        var dispose = client.DisposeAsync().AsTask();

        try
        {
            var session = await connect.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            Assert.True(((QuicSessionChannel)session).IsClosed);
        }
        catch (TransportException exception)
        {
            Assert.Equal(TransportErrorCode.Closed, exception.TransportErrorValue.Code);
        }
        catch (ObjectDisposedException)
        {
            // The client won the race before the connect entered its session setup.
        }

        await dispose.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        await client.DisposeAsync();
    }

    private static async Task<TransportReceiveResult> ReceiveAsync(ISessionChannel session) =>
        await session.ReceiveAsync(TestContext.Current.CancellationToken)
            .AsTask()
            .WaitAsync(TimeSpan.FromSeconds(5));

    private static QuicClientConnectionOptions RawClientOptions(
        TransportAddress address,
        QuicTestCertificate certificate,
        SslProtocols protocol = SslProtocols.Tls13) => new()
        {
            RemoteEndPoint = new IPEndPoint(IPAddress.Loopback, address.Port),
            ClientAuthenticationOptions = new SslClientAuthenticationOptions
            {
                TargetHost = address.Host,
                ApplicationProtocols = [new SslApplicationProtocol(QuicTransportOptions.DefaultAlpn)],
                EnabledSslProtocols = protocol,
                RemoteCertificateValidationCallback = (_, presented, _, errors) =>
                    QuicCertificate.IsRemoteCertificateValid(presented, errors, certificate.Fingerprint),
            },
            DefaultCloseErrorCode = QuicErrorMapper.NormalCloseCode,
            DefaultStreamErrorCode = QuicErrorMapper.ProtocolErrorCloseCode,
        };

    private static async Task<QuicConnection> ConnectRawAsync(
        TransportAddress address,
        QuicTestCertificate certificate)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        return await QuicConnection.ConnectAsync(RawClientOptions(address, certificate), cancellationToken);
    }

    private static async Task<QuicStream> OpenTaggedStreamAsync(
        QuicConnection connection,
        ChannelKind channel,
        CancellationToken ct)
    {
        var stream = await connection.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct);
        await stream.WriteAsync(new[] { QuicChannelMap.ToWireValue(channel) }, ct);
        return stream;
    }

    private static async Task<long?> ReadApplicationCloseCodeAsync(QuicStream stream)
    {
        try
        {
            var buffer = new byte[64];

            while (await stream.ReadAsync(buffer, TestContext.Current.CancellationToken) > 0)
            {
                // Drain until the peer aborts or closes.
            }

            return null;
        }
        catch (QuicException exception)
        {
            return exception.ApplicationErrorCode;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;

        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition did not become true within the timeout.");
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private static byte[] FramePayload(ChannelKind channel, int value, int innerLength = 8)
    {
        var frame = new byte[QuicFrameChannelPolicy.StreamHeaderLength + innerLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)innerLength);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), 1);
        frame[6] = 0;
        frame[7] = QuicChannelMap.ToWireValue(channel);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(12), 0);

        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(QuicFrameChannelPolicy.StreamHeaderLength), value);

        for (var index = QuicFrameChannelPolicy.StreamHeaderLength + sizeof(int); index < frame.Length; index++)
        {
            frame[index] = (byte)(value + index);
        }

        return frame;
    }
}
