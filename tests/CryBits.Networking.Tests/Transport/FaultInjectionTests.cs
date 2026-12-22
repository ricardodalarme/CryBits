using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Diagnostics;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests;

public sealed class FaultInjectionTests
{
    [Fact]
    public async Task Loss_DropsUnreliablePayloads()
    {
        var options = new LoopbackNetworkOptions
        {
            LossPermille = 1000,
            FaultSeed = 7,
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        await fixture.Client.SendAsync(
            TestSessions.Payload(1),
            TestSessions.Send(ChannelKind.Snapshots, DeliveryMode.Unreliable),
            TestContext.Current.CancellationToken);

        fixture.Network.Pump(TimeSpan.Zero);

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var received = await TestSessions.DrainAsync(fixture.Server);

        Assert.Empty(received);
        Assert.Equal(1, fixture.Client.Metrics.PacketsLost);
        Assert.Equal(0, fixture.Client.Metrics.PacketsSent);
        Assert.Contains(fixture.Network.Trace.Entries, entry => entry.Event == TransportTraceEvent.Dropped);
    }

    [Fact]
    public async Task Unreliable_NeverRetransmits()
    {
        var options = new LoopbackNetworkOptions
        {
            LossPermille = 1000,
            FaultSeed = 7,
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        await fixture.Client.SendAsync(
            TestSessions.Payload(1),
            TestSessions.Send(ChannelKind.Snapshots, DeliveryMode.UnreliableSequenced),
            TestContext.Current.CancellationToken);

        for (var pump = 0; pump < 10; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(1));
        }

        Assert.DoesNotContain(fixture.Network.Trace.Entries, entry => entry.Event == TransportTraceEvent.Retransmitted);
        Assert.Equal(1, fixture.Client.Metrics.PacketsLost);
    }

    [Fact]
    public async Task Reliable_RetransmitsAndClosesWhenItCannotDeliver()
    {
        var options = new LoopbackNetworkOptions
        {
            LossPermille = 1000,
            MaxTransmissionAttempts = 3,
            FaultSeed = 11,
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        await fixture.Client.SendAsync(
            TestSessions.Payload(1),
            TestSessions.Send(ChannelKind.Control, DeliveryMode.ReliableOrdered),
            TestContext.Current.CancellationToken);

        for (var pump = 0; pump < 10; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(1));
        }

        Assert.Empty(await TestSessions.DrainAsync(fixture.Server));
        Assert.True(fixture.ClientSession.IsClosed, "A reliable stream that cannot deliver must close the session.");
        Assert.Equal(TransportCloseReason.Timeout, fixture.ClientSession.CloseReason);
        Assert.Equal(3, fixture.Client.Metrics.PacketsLost);
        Assert.Equal(
            2,
            fixture.Network.Trace.Entries.Count(entry => entry.Event == TransportTraceEvent.Retransmitted));
        Assert.Single(
            fixture.Network.Trace.Entries,
            entry => entry.Event == TransportTraceEvent.Closed && entry.Session == fixture.Client.Id);
    }

    [Fact]
    public async Task Duplication_TransmitsTheSameUnreliablePayloadTwice()
    {
        var options = new LoopbackNetworkOptions
        {
            DuplicationPermille = 1000,
            FaultSeed = 13,
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        for (var index = 0; index < 3; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Snapshots, DeliveryMode.Unreliable),
                TestContext.Current.CancellationToken);
        }

        fixture.Network.Pump(TimeSpan.Zero);
        fixture.Network.Pump(TimeSpan.FromMilliseconds(5));

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var received = await TestSessions.DrainAsync(fixture.Server);

        Assert.Equal(6, received.Count);
        Assert.Equal(6, fixture.Client.Metrics.PacketsSent);
        Assert.Equal(
            3,
            fixture.Network.Trace.Entries.Count(entry => entry.Event == TransportTraceEvent.Duplicated));
    }

    [Fact]
    public async Task Latency_DelaysDeliveryUntilVirtualTimeElapses()
    {
        var options = new LoopbackNetworkOptions
        {
            Latency = TimeSpan.FromMilliseconds(50),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        await fixture.Client.SendAsync(
            TestSessions.Payload(5),
            TestSessions.Send(ChannelKind.Control),
            TestContext.Current.CancellationToken);

        var pending = fixture.Server.ReceiveAsync(TestContext.Current.CancellationToken).AsTask();

        fixture.Network.Pump(TimeSpan.FromMilliseconds(49));
        Assert.False(pending.IsCompleted, "A 50 ms link must not deliver at 49 ms.");

        fixture.Network.Pump(TimeSpan.FromMilliseconds(1));
        var result = await pending.WaitAsync(TestSessions.Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.FromMilliseconds(50), fixture.Network.Now);
        Assert.Equal(5, TestSessions.ReadValue(result.Payload));
    }

    [Fact]
    public async Task Reorder_DeliversOutOfOrderWithoutLoss()
    {
        var options = new LoopbackNetworkOptions
        {
            ReorderPermille = 1000,
            ReorderDelay = TimeSpan.FromMilliseconds(5),
            FaultSeed = 17,
            Bulk = new ChannelQueueOptions(64, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        const int count = 20;

        for (var index = 0; index < count; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Bulk, DeliveryMode.Unreliable),
                TestContext.Current.CancellationToken);
        }

        for (var pump = 0; pump < 20; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var values = (await TestSessions.DrainAsync(fixture.Server))
            .Select(result => TestSessions.ReadValue(result.Payload))
            .ToArray();

        Assert.Equal(count, values.Length);
        Assert.Equal(Enumerable.Range(0, count), values.Order());
        Assert.NotEqual(Enumerable.Range(0, count), values);
    }

    [Fact]
    public async Task Mtu_SplitsAndReassemblesPayloadsLargerThanTheUnit()
    {
        var options = new LoopbackNetworkOptions
        {
            MaxTransmissionUnit = 64,
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var payload = TestSessions.Payload(9, length: 200);

        await fixture.Client.SendAsync(payload, TestSessions.Send(ChannelKind.Bulk), TestContext.Current.CancellationToken);
        fixture.Network.Pump(TimeSpan.Zero);

        var result = await TestSessions.ReceiveAsync(fixture.Server);

        Assert.Equal(payload, result.Payload.ToArray());
        Assert.Equal(
            4,
            fixture.Network.Trace.Entries.Count(entry =>
                entry.Event == TransportTraceEvent.Scheduled && entry.Channel == ChannelKind.Bulk));
        Assert.Equal(4, fixture.Client.Metrics.PacketsSent);
    }

    [Fact]
    public async Task Mtu_AFragmentLossDropsTheWholeUnreliableMessage()
    {
        var delivered = new List<bool>();

        for (ulong seed = 1; seed <= 12; seed++)
        {
            var options = new LoopbackNetworkOptions
            {
                MaxTransmissionUnit = 64,
                LossPermille = 300,
                FaultSeed = seed,
            };

            await using var fixture = await LoopbackFixture.CreateAsync(options);
            var payload = TestSessions.Payload(3, length: 200);

            await fixture.Client.SendAsync(
                payload,
                TestSessions.Send(ChannelKind.Bulk, DeliveryMode.Unreliable),
                TestContext.Current.CancellationToken);

            fixture.Network.Pump(TimeSpan.Zero);
            await fixture.Client.CloseAsync(TransportCloseReason.Normal);
            var received = await TestSessions.DrainAsync(fixture.Server);

            foreach (var result in received)
            {
                Assert.Equal(payload, result.Payload.ToArray());
            }

            delivered.Add(received.Count == 1);
        }

        Assert.Contains(true, delivered);
        Assert.Contains(false, delivered);
    }

    [Fact]
    public async Task SameFaultSeed_ProducesAnIdenticalDeliveryTrace()
    {
        var first = await RunLossyScenarioAsync(seed: 0xABCDEF);
        var second = await RunLossyScenarioAsync(seed: 0xABCDEF);

        Assert.Equal(first.Trace, second.Trace);
        Assert.Equal(first.Values, second.Values);
        Assert.NotEmpty(first.Trace);
    }

    [Fact]
    public async Task DifferentFaultSeed_ProducesADifferentDeliveryTrace()
    {
        var first = await RunLossyScenarioAsync(seed: 1);
        var second = await RunLossyScenarioAsync(seed: 2);

        Assert.NotEqual(first.Trace, second.Trace);
    }

    private static async Task<(string Trace, int[] Values)> RunLossyScenarioAsync(ulong seed)
    {
        var options = new LoopbackNetworkOptions
        {
            Latency = TimeSpan.FromMilliseconds(1),
            Jitter = TimeSpan.FromMilliseconds(2),
            LossPermille = 300,
            DuplicationPermille = 200,
            ReorderPermille = 300,
            ReorderDelay = TimeSpan.FromMilliseconds(3),
            FaultSeed = seed,
            Commands = new ChannelQueueOptions(80, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        for (var index = 0; index < 40; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Commands, DeliveryMode.ReliableUnordered),
                TestContext.Current.CancellationToken);
        }

        for (var pump = 0; pump < 120; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(2));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);

        var values = (await TestSessions.DrainAsync(fixture.Server))
            .Select(result => TestSessions.ReadValue(result.Payload))
            .ToArray();

        return (fixture.Network.Trace.Format(), values);
    }
}
