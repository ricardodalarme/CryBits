using System.Text;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests.Transport;

/// <summary>
/// Cross-cutting loopback behaviour: resequencing, close semantics, dispose, and determinism.
/// </summary>
public sealed class LoopbackHardeningTests
{
    [Fact]
    public async Task ReliableOrdered_ResequencesUnderReorderAndDelay_WithoutLossOrDuplicates()
    {
        var options = new LoopbackNetworkOptions
        {
            Latency = TimeSpan.FromMilliseconds(2),
            Jitter = TimeSpan.FromMilliseconds(8),
            ReorderPermille = 1000,
            ReorderDelay = TimeSpan.FromMilliseconds(8),
            FaultSeed = 0x5EED_4001,
            Commands = new ChannelQueueOptions(64, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        const int Count = 20;

        for (var value = 0; value < Count; value++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(value),
                TestSessions.Send(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
                TestContext.Current.CancellationToken
            );
        }

        for (var pump = 0; pump < 60; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var received = await TestSessions.DrainAsync(fixture.Server);

        Assert.Equal(Count, received.Count);
        Assert.Equal(Enumerable.Range(0, Count), received.Select(result => TestSessions.ReadValue(result.Payload)));
        Assert.Equal(0, fixture.Client.Metrics.PacketsLost);
        Assert.Equal(0, fixture.Server.Metrics.PacketsLost);
    }

    [Fact]
    public async Task Close_WhileReceiveIsPending_ReturnsClosedWithTheReason()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();
        var pending = fixture.Server.ReceiveAsync(TestContext.Current.CancellationToken).AsTask();

        Assert.False(pending.IsCompleted);

        await fixture.Client.CloseAsync(TransportCloseReason.ProtocolError);

        var result = await pending.WaitAsync(TestSessions.Timeout, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(TransportErrorCode.Closed, result.Error!.Value.Code);
        Assert.Equal(TransportCloseReason.ProtocolError, fixture.Server.CloseReason);
    }

    [Fact]
    public async Task Dispose_MapsToClosedOnTheChannelSurface()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();
        var client = fixture.Client;

        await client.DisposeAsync();

        Assert.Equal(TransportCloseReason.Normal, client.CloseReason);

        var receive = await client.ReceiveAsync(TestContext.Current.CancellationToken);
        Assert.False(receive.Success);
        Assert.Equal(TransportErrorCode.Closed, receive.Error!.Value.Code);

        var error = await Assert.ThrowsAsync<TransportException>(async () =>
            await client.SendAsync(
                TestSessions.Payload(1),
                TestSessions.Send(ChannelKind.Control),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(TransportErrorCode.Closed, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task SameSeed_ProducesAnIdenticalProjectionThatIgnoresSessionIds()
    {
        var first = await RunResilientScenarioAsync(seed: 0x5EED_4002);
        var second = await RunResilientScenarioAsync(seed: 0x5EED_4002);

        Assert.Equal(first.Projection, second.Projection);
        Assert.Equal(first.Values, second.Values);
        Assert.NotEmpty(first.Projection);
    }

    [Fact]
    public async Task DifferentSeeds_ProduceDifferentTrafficButTheSameDeliveredSet()
    {
        var first = await RunResilientScenarioAsync(seed: 0x5EED_4003);
        var second = await RunResilientScenarioAsync(seed: 0x5EED_4004);

        Assert.NotEqual(first.Projection, second.Projection);
        Assert.Equal(Enumerable.Range(0, 32), first.Values);
        Assert.Equal(Enumerable.Range(0, 32), second.Values);
    }

    private static async Task<(string Projection, int[] Values)> RunResilientScenarioAsync(ulong seed)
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
            Commands = new ChannelQueueOptions(64, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        for (var value = 0; value < 32; value++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(value),
                TestSessions.Send(ChannelKind.Commands, DeliveryMode.ReliableUnordered),
                TestContext.Current.CancellationToken
            );
        }

        for (var pump = 0; pump < 120; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(2));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var values = (await TestSessions.DrainAsync(fixture.Server))
            .Select(result => TestSessions.ReadValue(result.Payload))
            .Order()
            .ToArray();

        var projection = new StringBuilder();

        foreach (var entry in fixture.Network.Trace.Entries)
        {
            projection
                .Append(entry.Time.Ticks)
                .Append('|')
                .Append(entry.Channel)
                .Append('|')
                .Append(entry.Sequence)
                .Append('|')
                .Append(entry.FragmentIndex)
                .Append('/')
                .Append(entry.FragmentCount)
                .Append('|')
                .Append(entry.Bytes)
                .Append('|')
                .Append(entry.Event)
                .Append('\n');
        }

        return (projection.ToString(), values);
    }
}
