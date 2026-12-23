using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Udp;

namespace CryBits.Networking.Tests;

/// <summary>Runs the transport over real UDP sockets on 127.0.0.1.</summary>
public sealed class UdpTransportTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(DeliveryMode.ReliableOrdered)]
    [InlineData(DeliveryMode.ReliableUnordered)]
    [InlineData(DeliveryMode.UnreliableSequenced)]
    [InlineData(DeliveryMode.Unreliable)]
    public async Task EveryDeliveryMode_TravelsBothWaysOnEveryChannel(DeliveryMode delivery)
    {
        await using var pair = await Pair.CreateAsync();

        foreach (var channel in Enum.GetValues<ChannelKind>())
        {
            var payload = TestSessions.Payload((int)channel, 64);

            foreach (var (from, to) in new[] { (pair.Client, pair.Server), (pair.Server, pair.Client) })
            {
                await from.SendAsync(payload, TestSessions.Send(channel, delivery), Ct);
                var received = await TestSessions.ReceiveAsync(to);

                Assert.True(received.Success);
                Assert.Equal(channel, received.Channel);
                Assert.Equal(payload, received.Payload.ToArray());
            }
        }
    }

    [Fact]
    public async Task Sessions_AreDistinctAndSupportUnreliableSnapshots()
    {
        await using var pair = await Pair.CreateAsync();

        Assert.NotEqual(pair.Client.Id, pair.Server.Id);
        Assert.True(pair.Client.SupportsUnreliableSnapshots);
        Assert.True(pair.Server.SupportsUnreliableSnapshots);
        Assert.Null(pair.Client.CloseReason);
    }

    [Theory]
    [InlineData(DeliveryMode.Unreliable)]
    [InlineData(DeliveryMode.UnreliableSequenced)]
    public async Task UnreliableMessageLargerThanAPacket_FailsWithAClearErrorAndKeepsTheSession(DeliveryMode delivery)
    {
        await using var pair = await Pair.CreateAsync();

        var error = await Assert.ThrowsAsync<TransportException>(
            async () => await pair.Client.SendAsync(new byte[4000], TestSessions.Send(ChannelKind.Snapshots, delivery), Ct));

        Assert.Equal(TransportErrorCode.Unsupported, error.TransportErrorValue.Code);
        Assert.Contains("one packet", error.Message, StringComparison.Ordinal);

        await pair.Client.SendAsync(TestSessions.Payload(7), TestSessions.Send(ChannelKind.Snapshots, delivery), Ct);
        Assert.Equal(7, TestSessions.ReadValue((await TestSessions.ReceiveAsync(pair.Server)).Payload));
    }

    [Fact]
    public async Task LargeReliableMessage_IsDeliveredBeforeTheCloseThatFollowsIt()
    {
        // This is about order, so a loaded machine must not make the close give up.
        var patient = TimeSpan.FromMinutes(1);
        await using var pair = await Pair.CreateAsync(new UdpTransportOptions
        {
            CloseDrainTimeout = patient,
            CloseDrainLimit = patient,
            DisconnectTimeout = patient,
        });
        var payload = TestSessions.Payload(9, 512 * 1024);

        await pair.Server.SendAsync(payload, TestSessions.Send(ChannelKind.Bulk), Ct);
        await pair.Server.CloseAsync(TransportCloseReason.ServerShutdown);

        var received = await TestSessions.ReceiveAsync(pair.Client);
        Assert.Equal(payload, received.Payload.ToArray());

        var closed = await TestSessions.ReceiveAsync(pair.Client);
        Assert.Equal(TransportErrorCode.Closed, closed.Error?.Code);
        Assert.Equal(TransportCloseReason.ServerShutdown, pair.Client.CloseReason);
    }

    [Fact]
    public async Task AFullSendQueue_WaitsInsteadOfLosingMessages()
    {
        var options = new UdpTransportOptions { SendQueue = new ChannelQueueOptions(1, BackpressurePolicy.Await) };
        await using var pair = await Pair.CreateAsync(options);

        for (var value = 0; value < 20; value++)
        {
            await pair.Client.SendAsync(TestSessions.Payload(value), TestSessions.Send(ChannelKind.Commands), Ct)
                .AsTask().WaitAsync(TestSessions.Timeout, Ct);
        }

        for (var value = 0; value < 20; value++)
        {
            Assert.Equal(value, TestSessions.ReadValue((await TestSessions.ReceiveAsync(pair.Server)).Payload));
        }
    }

    [Fact]
    public async Task A_reader_that_falls_far_behind_is_disconnected()
    {
        var options = new UdpTransportOptions { SendQueue = new ChannelQueueOptions(1, BackpressurePolicy.Await) };
        await using var pair = await Pair.CreateAsync(options);

        Task[] sends = [.. Enumerable.Range(0, 100).Select(value =>
            pair.Server.SendAsync(TestSessions.Payload(value), TestSessions.Send(ChannelKind.Control), Ct).AsTask())];

        await Assert.ThrowsAsync<TransportException>(() => Task.WhenAll(sends).WaitAsync(TestSessions.Timeout, Ct));
        Assert.NotNull(pair.Server.CloseReason);
    }

    [Fact]
    public async Task ReliableMessageNobodyCanHold_ClosesTheSession()
    {
        await using var pair = await Pair.CreateAsync(new UdpTransportOptions { InboundCapacity = 1 });

        await pair.Client.SendAsync(TestSessions.Payload(1), TestSessions.Send(ChannelKind.Commands), Ct);
        await pair.Client.SendAsync(TestSessions.Payload(2), TestSessions.Send(ChannelKind.Commands), Ct);

        // The client learns about it from the server's disconnect.
        var result = await TestSessions.ReceiveAsync(pair.Client);

        Assert.False(result.Success);
        Assert.Equal(TransportCloseReason.ProtocolError, pair.Client.CloseReason);
        Assert.Equal(TransportCloseReason.ProtocolError, pair.Server.CloseReason);
    }

    [Fact]
    public async Task DataThatArrivesAfterAClose_DoesNotReopenASession()
    {
        for (var round = 0; round < 10; round++)
        {
            await using var pair = await Pair.CreateAsync();

            // The client keeps sending until it hears of the close, so some packets reach a peer
            // that is shutting down.
            var sending = Task.Run(
                async () =>
                {
                    while (pair.Client.CloseReason is null)
                    {
                        try
                        {
                            await pair.Client.SendAsync(
                                TestSessions.Payload(1),
                                TestSessions.Send(ChannelKind.Snapshots, DeliveryMode.Unreliable),
                                Ct);
                        }
                        catch (TransportException)
                        {
                            return;
                        }

                        await Task.Yield();
                    }
                },
                Ct);

            await TestSessions.ReceiveAsync(pair.Server);
            await pair.Server.CloseAsync(TransportCloseReason.ProtocolError);
            await sending.WaitAsync(TestSessions.Timeout, Ct);
            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);

            Assert.Equal(0, pair.Listener.SessionCount);
        }
    }

    [Fact]
    public async Task OneChannel_KeepsItsFirstDeliveryMode()
    {
        await using var pair = await Pair.CreateAsync();
        await pair.Client.SendAsync(TestSessions.Payload(1), TestSessions.Send(ChannelKind.Commands), Ct);

        var error = await Assert.ThrowsAsync<TransportException>(async () => await pair.Client.SendAsync(
            TestSessions.Payload(2),
            TestSessions.Send(ChannelKind.Commands, DeliveryMode.Unreliable),
            Ct));

        Assert.Equal(TransportErrorCode.Unsupported, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task Close_ReportsClosedOnBothSidesAndRefusesSends()
    {
        await using var pair = await Pair.CreateAsync();

        await pair.Client.CloseAsync(TransportCloseReason.Normal);
        await pair.Client.CloseAsync(TransportCloseReason.Normal);

        Assert.False((await TestSessions.ReceiveAsync(pair.Server)).Success);
        Assert.Equal(TransportCloseReason.Normal, pair.Server.CloseReason);

        var error = await Assert.ThrowsAsync<TransportException>(async () => await pair.Client.SendAsync(
            TestSessions.Payload(1), TestSessions.Send(ChannelKind.Control), Ct));
        Assert.Equal(TransportErrorCode.Closed, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task ListenerShutdown_ClosesSessionsAndPendingAccepts()
    {
        await using var pair = await Pair.CreateAsync();
        var accept = pair.Listener.AcceptAsync(Ct).AsTask();

        await pair.Listener.DisposeAsync();

        Assert.False((await TestSessions.ReceiveAsync(pair.Client)).Success);
        Assert.Equal(TransportCloseReason.ServerShutdown, pair.Client.CloseReason);
        await Assert.ThrowsAsync<TransportException>(() => accept);
    }

    [Fact]
    public async Task Connect_WithAnotherProtocolKey_IsRefused()
    {
        var trusted = new UdpTransportOptions { AllowLoopbackTrusted = true };
        await using var listener = new UdpTransportListener(new TransportAddress("127.0.0.1", 0), trusted);
        await using var client = new UdpTransportClient(trusted with { ProtocolKey = "other game" });

        var error = await Assert.ThrowsAsync<TransportException>(
            async () => await client.ConnectAsync(listener.LocalAddress, Ct));

        Assert.Equal(TransportErrorCode.Unsupported, error.TransportErrorValue.Code);
    }

    private sealed class Pair : IAsyncDisposable
    {
        private readonly UdpTransportClient _client;

        private Pair(UdpTransportListener listener, UdpTransportClient client, ISessionChannel clientSession, ISessionChannel server)
        {
            Listener = listener;
            _client = client;
            Client = clientSession;
            Server = server;
        }

        public UdpTransportListener Listener { get; }

        public ISessionChannel Client { get; }

        public ISessionChannel Server { get; }

        public static async Task<Pair> CreateAsync(UdpTransportOptions? options = null)
        {
            UdpTransportOptions trusted = (options ?? new UdpTransportOptions()) with { AllowLoopbackTrusted = true };
            var listener = new UdpTransportListener(new TransportAddress("127.0.0.1", 0), trusted);
            var client = new UdpTransportClient(trusted);
            var session = await client.ConnectAsync(listener.LocalAddress, Ct).AsTask().WaitAsync(TestSessions.Timeout, Ct);
            var server = await listener.AcceptAsync(Ct).AsTask().WaitAsync(TestSessions.Timeout, Ct);

            return new Pair(listener, client, session, server);
        }

        public async ValueTask DisposeAsync()
        {
            await _client.DisposeAsync();
            await Listener.DisposeAsync();
        }
    }
}
