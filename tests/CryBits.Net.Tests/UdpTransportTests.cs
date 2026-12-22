using CryBits.Net.Abstractions;
using CryBits.Net.Channels;
using CryBits.Net.Udp;

namespace CryBits.Net.Tests;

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
        await using var pair = await Pair.CreateAsync();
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
    public async Task CloseOnASlowLink_WaitsWhileTheMessageKeepsMoving()
    {
        // Several seconds of traffic, well past the time a close waits without progress.
        await using var pair = await Pair.CreateAsync(throttle: 200 * 1024);
        var payload = TestSessions.Payload(9, 256 * 1024);

        await pair.Server.SendAsync(payload, TestSessions.Send(ChannelKind.Bulk), Ct);
        await pair.Server.CloseAsync(TransportCloseReason.ServerShutdown).AsTask().WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var received = await TestSessions.ReceiveAsync(pair.Client);
        Assert.Equal(payload, received.Payload.ToArray());
    }

    [Theory]
    [InlineData(200, 30_000)]
    [InlineData(30_000, 200)]
    public async Task CloseTowardAPeerThatCannotFinish_GivesUp(int stallMilliseconds, int limitMilliseconds)
    {
        var options = new UdpTransportOptions
        {
            CloseDrainTimeout = TimeSpan.FromMilliseconds(stallMilliseconds),
            CloseDrainLimit = TimeSpan.FromMilliseconds(limitMilliseconds),
            DisconnectTimeout = TimeSpan.FromMinutes(1),
        };

        // The first case loses everything. The second trickles and would need about a minute.
        var trickle = limitMilliseconds < stallMilliseconds;
        await using var pair = await Pair.CreateAsync(options, throttle: 8 * 1024);
        if (!trickle)
        {
            pair.Link!.Cut();
        }

        await pair.Server.SendAsync(TestSessions.Payload(9, 512 * 1024), TestSessions.Send(ChannelKind.Bulk), Ct);

        await pair.Server.CloseAsync(TransportCloseReason.ServerShutdown).AsTask().WaitAsync(TestSessions.Timeout, Ct);
        Assert.Equal(TransportCloseReason.ServerShutdown, pair.Server.CloseReason);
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
        await using var listener = new UdpTransportListener(new TransportAddress("127.0.0.1", 0));
        await using var client = new UdpTransportClient(new UdpTransportOptions { ProtocolKey = "other game" });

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

        public SlowLink? Link { get; private init; }

        /// <summary>A pair, through a link of <paramref name="throttle"/> bytes per second when given.</summary>
        public static async Task<Pair> CreateAsync(UdpTransportOptions? options = null, int? throttle = null)
        {
            var listener = new UdpTransportListener(new TransportAddress("127.0.0.1", 0), options);
            var client = new UdpTransportClient(options);
            var link = throttle is { } rate ? new SlowLink(listener.LocalAddress.Port, rate) : null;
            var address = link is null ? listener.LocalAddress : listener.LocalAddress with { Port = link.Port };
            var session = await client.ConnectAsync(address, Ct).AsTask().WaitAsync(TestSessions.Timeout, Ct);
            var server = await listener.AcceptAsync(Ct).AsTask().WaitAsync(TestSessions.Timeout, Ct);

            return new Pair(listener, client, session, server) { Link = link };
        }

        public async ValueTask DisposeAsync()
        {
            await _client.DisposeAsync();
            await Listener.DisposeAsync();
            if (Link is not null)
            {
                await Link.DisposeAsync();
            }
        }
    }
}
