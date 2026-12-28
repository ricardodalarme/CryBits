using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests.Transport;

public sealed class MetricsTests
{
    [Fact]
    public async Task PerfectLink_CountsBytesAndPacketsOnBothEnds()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();
        const int Size = 100;

        for (var index = 0; index < 3; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index, Size),
                TestSessions.Send(ChannelKind.Bulk),
                TestContext.Current.CancellationToken
            );
        }

        fixture.Network.Pump(TimeSpan.Zero);

        for (var index = 0; index < 3; index++)
        {
            await TestSessions.ReceiveAsync(fixture.Server);
        }

        var sent = fixture.Client.Metrics;
        Assert.Equal(3 * Size, sent.BytesSent);
        Assert.Equal(3, sent.PacketsSent);
        Assert.Equal(0, sent.BytesReceived);
        Assert.Equal(0, sent.PacketsReceived);
        Assert.Equal(0, sent.PacketsLost);

        var received = fixture.Server.Metrics;
        Assert.Equal(3 * Size, received.BytesReceived);
        Assert.Equal(3, received.PacketsReceived);
        Assert.Equal(0, received.PacketsLost);
    }

    [Fact]
    public async Task Loss_IsCountedAsPacketsThatNeverReachedTheApplication()
    {
        var options = new LoopbackNetworkOptions { LossPermille = 1000, FaultSeed = 21 };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        for (var index = 0; index < 4; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Snapshots, DeliveryMode.Unreliable),
                TestContext.Current.CancellationToken
            );
        }

        fixture.Network.Pump(TimeSpan.Zero);

        Assert.Equal(4, fixture.Client.Metrics.PacketsLost);
        Assert.Equal(0, fixture.Client.Metrics.BytesSent);
        Assert.Equal(0, fixture.Server.Metrics.PacketsReceived);
    }

    [Fact]
    public async Task RoundTrip_IsMeasuredFromTheVirtualLatency()
    {
        var options = new LoopbackNetworkOptions { Latency = TimeSpan.FromMilliseconds(10) };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        await fixture.Client.SendAsync(
            TestSessions.Payload(1),
            TestSessions.Send(ChannelKind.Control),
            TestContext.Current.CancellationToken
        );

        fixture.Network.Pump(TimeSpan.FromMilliseconds(10));
        await TestSessions.ReceiveAsync(fixture.Server);

        var metrics = fixture.Client.Metrics;
        Assert.Equal(20, metrics.RoundTripMilliseconds);
        Assert.Equal(0, metrics.JitterMilliseconds);
    }

    [Fact]
    public async Task Jitter_IsMeasuredWhenTheLinkVaries()
    {
        var options = new LoopbackNetworkOptions
        {
            Latency = TimeSpan.FromMilliseconds(10),
            Jitter = TimeSpan.FromMilliseconds(10),
            FaultSeed = 23,
            Commands = new ChannelQueueOptions(32, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        for (var index = 0; index < 10; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Commands, DeliveryMode.ReliableUnordered),
                TestContext.Current.CancellationToken
            );
        }

        for (var pump = 0; pump < 10; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        }

        var metrics = fixture.Client.Metrics;
        Assert.Equal(10, metrics.PacketsSent);
        Assert.InRange(metrics.RoundTripMilliseconds, 20, 40);
        Assert.True(metrics.JitterMilliseconds > 0, "A jittering link must report a non-zero variation.");
    }

    [Fact]
    public async Task Metrics_AreIdenticalForTheSameFaultSeed()
    {
        var first = await MeasureAsync(seed: 99);
        var second = await MeasureAsync(seed: 99);

        Assert.Equal(first, second);
    }

    private static async Task<ConnectionMetrics> MeasureAsync(ulong seed)
    {
        var options = new LoopbackNetworkOptions
        {
            Latency = TimeSpan.FromMilliseconds(4),
            Jitter = TimeSpan.FromMilliseconds(6),
            LossPermille = 200,
            DuplicationPermille = 100,
            FaultSeed = seed,
            Commands = new ChannelQueueOptions(64, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        for (var index = 0; index < 32; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Commands, DeliveryMode.ReliableUnordered),
                TestContext.Current.CancellationToken
            );
        }

        for (var pump = 0; pump < 60; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(2));
        }

        return fixture.Client.Metrics;
    }
}
