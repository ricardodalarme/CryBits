// System.Net.Quic is annotated with OS platform support; these tests probe IsSupported instead.
#pragma warning disable CA1416

using CryBits.Net.Abstractions;
using CryBits.Net.Channels;
using CryBits.Net.Quic;
using System.Buffers.Binary;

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
    private static readonly SendOptions Snapshots = new(ChannelKind.Snapshots, DeliveryMode.Unreliable);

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
    public async Task SnapshotSend_ReportsThatQuicDatagramsAreUnavailable()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();

        Assert.False(fixture.ClientSession.SupportsDatagrams);

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ClientSession.SendAsync(
                FramePayload(ChannelKind.Snapshots, 20),
                Snapshots,
                TestContext.Current.CancellationToken));

        Assert.Equal(TransportErrorCode.Unsupported, exception.TransportErrorValue.Code);
        Assert.Contains("datagram", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OversizeControlPayload_IsRejected()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ClientSession.SendAsync(
                FramePayload(ChannelKind.Control, 0, (64 * 1024) + 1),
                Control,
                TestContext.Current.CancellationToken));

        Assert.Equal(TransportErrorCode.Malformed, exception.TransportErrorValue.Code);
    }

    [Fact]
    public async Task OversizeBulkPayload_IsRejected()
    {
        QuicTestEnvironment.SkipIfUnsupported();

        await using var fixture = await QuicTestFixture.CreateAsync();

        var exception = await Assert.ThrowsAsync<TransportException>(
            async () => await fixture.ClientSession.SendAsync(
                FramePayload(ChannelKind.Bulk, 0, (1024 * 1024) + 1),
                Bulk,
                TestContext.Current.CancellationToken));

        Assert.Equal(TransportErrorCode.Malformed, exception.TransportErrorValue.Code);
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
    public async Task Metrics_RecordPayloadTraffic()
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

        // System.Net.Quic does not expose RTT or jitter, so they must stay unsynthesized.
        Assert.Equal(0, sent.RoundTripMilliseconds);
        Assert.Equal(0, sent.JitterMilliseconds);
    }

    [Fact]
    public async Task RejectingBulkQueue_RaisesBackpressureInsteadOfBufferingUnboundedly()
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

    private static async Task<TransportReceiveResult> ReceiveAsync(ISessionChannel session) =>
        await session.ReceiveAsync(TestContext.Current.CancellationToken)
            .AsTask()
            .WaitAsync(TimeSpan.FromSeconds(5));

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
