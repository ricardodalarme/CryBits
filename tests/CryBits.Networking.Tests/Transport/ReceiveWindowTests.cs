using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests.Transport;

/// <summary>
/// Focuses on the receive window: what the sender may put on the wire, and when it must stop.
/// </summary>
public sealed class ReceiveWindowTests
{
    [Fact]
    public async Task BurstLargerThanTheWindow_IsSpreadAcrossPumpsWithoutLoss()
    {
        var options = new LoopbackNetworkOptions
        {
            Latency = TimeSpan.FromMilliseconds(10),
            Bulk = new ChannelQueueOptions(4, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var sendOptions = TestSessions.Send(ChannelKind.Bulk, DeliveryMode.ReliableOrdered);

        for (var value = 0; value < 4; value++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(value),
                sendOptions,
                TestContext.Current.CancellationToken
            );
        }

        fixture.Network.Pump(TimeSpan.Zero);
        Assert.Equal(4, fixture.Client.Metrics.PacketsSent);

        // The first four messages are still on the wire, so they already occupy the whole window.
        // A second burst may be queued but must not be scheduled past the receiver's capacity.
        for (var value = 4; value < 8; value++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(value),
                sendOptions,
                TestContext.Current.CancellationToken
            );
        }

        fixture.Network.Pump(TimeSpan.Zero);
        Assert.Equal(4, fixture.Client.Metrics.PacketsSent);

        // The receiver lags one pump: it fills its window but has not dequeued anything yet.
        fixture.Network.Pump(TimeSpan.FromMilliseconds(10));

        for (var value = 0; value < 4; value++)
        {
            Assert.Equal(value, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));
        }

        fixture.Network.Pump(TimeSpan.Zero);
        Assert.Equal(8, fixture.Client.Metrics.PacketsSent);

        fixture.Network.Pump(TimeSpan.FromMilliseconds(10));

        for (var value = 4; value < 8; value++)
        {
            Assert.Equal(value, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));
        }

        Assert.Equal(0, fixture.Server.Metrics.PacketsLost);
        Assert.Equal(8, fixture.Client.Metrics.PacketsSent);
        Assert.Equal(8, fixture.Server.Metrics.PacketsReceived);

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        Assert.Empty(await TestSessions.DrainAsync(fixture.Server));
    }

    [Fact]
    public async Task FullWindow_StallsTheSenderInsteadOfDroppingPayloads()
    {
        var options = new LoopbackNetworkOptions
        {
            Latency = TimeSpan.FromMilliseconds(10),
            Jitter = TimeSpan.FromMilliseconds(5),
            FaultSeed = 0x5EED_2001,
            Commands = new ChannelQueueOptions(3, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var sendOptions = TestSessions.Send(ChannelKind.Commands, DeliveryMode.Unreliable);

        for (var value = 0; value < 3; value++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(value),
                sendOptions,
                TestContext.Current.CancellationToken
            );
        }

        fixture.Network.Pump(TimeSpan.Zero);

        // Delayed messages still own their window slot until they are delivered, even while the
        // receiver has dequeued nothing.
        await fixture.Client.SendAsync(TestSessions.Payload(3), sendOptions, TestContext.Current.CancellationToken);
        fixture.Network.Pump(TimeSpan.Zero);

        Assert.Equal(3, fixture.Client.Metrics.PacketsSent);
        Assert.Equal(0, fixture.Client.Metrics.PacketsLost);

        for (var pump = 0; pump < 10; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        }

        var window = await TestSessions.DrainAvailableAsync(fixture.Server);
        Assert.Equal(3, window.Count);
        Assert.Equal(Enumerable.Range(0, 3), window.Select(result => TestSessions.ReadValue(result.Payload)).Order());
        Assert.Equal(3, fixture.Client.Metrics.PacketsSent);

        // The queued fourth payload only becomes eligible once the application frees a slot.
        fixture.Network.Pump(TimeSpan.Zero);
        Assert.Equal(4, fixture.Client.Metrics.PacketsSent);

        fixture.Network.Pump(TimeSpan.FromMilliseconds(20));

        var last = await TestSessions.ReceiveAsync(fixture.Server);
        Assert.Equal(3, TestSessions.ReadValue(last.Payload));
        Assert.Equal(4, fixture.Client.Metrics.PacketsSent);
        Assert.Equal(0, fixture.Server.Metrics.PacketsLost);
    }
}
