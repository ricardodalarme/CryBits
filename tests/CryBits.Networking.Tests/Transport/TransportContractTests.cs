using CryBits.Networking.Abstractions;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests.Transport;

public sealed class TransportContractTests
{
    [Fact]
    public async Task Connect_AndAccept_CreatePairedSessions()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        Assert.NotEqual(SessionId.Empty, fixture.Client.Id);
        Assert.NotEqual(SessionId.Empty, fixture.Server.Id);
        Assert.NotEqual(fixture.Client.Id, fixture.Server.Id);
        Assert.Equal(new TransportAddress("127.0.0.1", 47000), fixture.ServerSession.LocalAddress);
        Assert.Equal(fixture.ServerSession.LocalAddress, fixture.ClientSession.RemoteAddress);
        Assert.Equal(fixture.ClientSession.LocalAddress, fixture.ServerSession.RemoteAddress);
    }

    [Fact]
    public async Task Connect_WithoutListener_ReportsUnsupported()
    {
        var network = new LoopbackNetwork();
        await using var client = network.CreateClient();

        var error = await Assert.ThrowsAsync<TransportException>(async () =>
            await client.ConnectAsync(new TransportAddress("127.0.0.1", 9), TestContext.Current.CancellationToken)
        );

        Assert.Equal(TransportErrorCode.Unsupported, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task CreateListener_TwiceOnTheSameAddress_Throws()
    {
        var network = new LoopbackNetwork();
        var listener = network.CreateListener(new TransportAddress("127.0.0.1", 47100));

        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                network.CreateListener(new TransportAddress("127.0.0.1", 47100))
            );
        }
        finally
        {
            await listener.DisposeAsync();
        }
    }

    [Fact]
    public async Task Metrics_StartAtZero()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        var metrics = fixture.Client.Metrics;

        Assert.Equal(0, metrics.BytesSent);
        Assert.Equal(0, metrics.BytesReceived);
        Assert.Equal(0, metrics.PacketsSent);
        Assert.Equal(0, metrics.PacketsReceived);
        Assert.Equal(0, metrics.PacketsLost);
        Assert.Equal(0, metrics.RoundTripMilliseconds);
        Assert.Equal(0, metrics.JitterMilliseconds);
        Assert.Equal(0, metrics.SnapshotsCoalesced);
    }

    [Fact]
    public async Task SessionCapabilities_AdvertiseUnreliableSnapshots()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        Assert.True(fixture.Client.Capabilities.SupportsUnreliableSnapshots);
        Assert.True(fixture.Client.SupportsUnreliableSnapshots);
        Assert.True(fixture.Server.Capabilities.SupportsUnreliableSnapshots);
        Assert.True(fixture.Server.SupportsUnreliableSnapshots);
    }

    [Theory]
    [InlineData(ChannelKind.Control, DeliveryMode.ReliableOrdered)]
    [InlineData(ChannelKind.Control, DeliveryMode.ReliableUnordered)]
    [InlineData(ChannelKind.Control, DeliveryMode.UnreliableSequenced)]
    [InlineData(ChannelKind.Control, DeliveryMode.Unreliable)]
    [InlineData(ChannelKind.Commands, DeliveryMode.ReliableOrdered)]
    [InlineData(ChannelKind.Commands, DeliveryMode.ReliableUnordered)]
    [InlineData(ChannelKind.Commands, DeliveryMode.UnreliableSequenced)]
    [InlineData(ChannelKind.Commands, DeliveryMode.Unreliable)]
    [InlineData(ChannelKind.Bulk, DeliveryMode.ReliableOrdered)]
    [InlineData(ChannelKind.Bulk, DeliveryMode.ReliableUnordered)]
    [InlineData(ChannelKind.Bulk, DeliveryMode.UnreliableSequenced)]
    [InlineData(ChannelKind.Bulk, DeliveryMode.Unreliable)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.ReliableOrdered)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.ReliableUnordered)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.UnreliableSequenced)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.Unreliable)]
    public async Task SendAndReceive_OnEveryChannelAndDeliveryMode(ChannelKind channel, DeliveryMode delivery)
    {
        await using var fixture = await LoopbackFixture.CreateAsync();
        var payload = TestSessions.Payload(42);

        await fixture.Client.SendAsync(
            payload,
            TestSessions.Send(channel, delivery),
            TestContext.Current.CancellationToken
        );
        fixture.Network.Pump(TimeSpan.Zero);

        var result = await TestSessions.ReceiveAsync(fixture.Server);

        Assert.True(result.Success);
        Assert.Equal(channel, result.Channel);
        Assert.Equal(payload, result.Payload.ToArray());
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task Send_NullPayload_IsCopiedBeforeTheCallerReusesIt()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();
        var payload = new byte[] { 1, 2, 3 };

        await fixture.Client.SendAsync(
            payload,
            TestSessions.Send(ChannelKind.Commands),
            TestContext.Current.CancellationToken
        );
        payload[0] = 99;
        fixture.Network.Pump(TimeSpan.Zero);

        var result = await TestSessions.ReceiveAsync(fixture.Server);

        Assert.Equal(new byte[] { 1, 2, 3 }, result.Payload.ToArray());
    }

    [Fact]
    public async Task Send_UndefinedChannel_Throws()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await fixture.Client.SendAsync(
                TestSessions.Payload(1),
                new SendOptions((ChannelKind)17, DeliveryMode.ReliableOrdered),
                TestContext.Current.CancellationToken
            )
        );
    }

    [Fact]
    public async Task Send_UndefinedDelivery_Throws()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await fixture.Client.SendAsync(
                TestSessions.Payload(1),
                new SendOptions(ChannelKind.Control, (DeliveryMode)17),
                TestContext.Current.CancellationToken
            )
        );
    }
}
