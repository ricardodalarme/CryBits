using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Diagnostics;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests.Transport;

/// <summary>
/// Covers the per-channel delivery-mode contract and reliable duplicate suppression.
/// </summary>
public sealed class ChannelModeTests
{
    [Fact]
    public async Task MixingDeliveryModesOnOneChannel_IsRejectedWithoutAffectingOtherChannels()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        await fixture.Client.SendAsync(
            TestSessions.Payload(1),
            TestSessions.Send(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
            TestContext.Current.CancellationToken
        );

        var error = await Assert.ThrowsAsync<TransportException>(async () =>
            await fixture.Client.SendAsync(
                TestSessions.Payload(2),
                TestSessions.Send(ChannelKind.Commands, DeliveryMode.ReliableUnordered),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(TransportErrorCode.Unsupported, error.TransportErrorValue.Code);

        // Another channel owns its own mode and is unaffected by the first channel's binding.
        await fixture.Client.SendAsync(
            TestSessions.Payload(3),
            TestSessions.Send(ChannelKind.Bulk, DeliveryMode.Unreliable),
            TestContext.Current.CancellationToken
        );

        fixture.Network.Pump(TimeSpan.Zero);

        var commands = await TestSessions.ReceiveAsync(fixture.Server);
        var bulk = await TestSessions.ReceiveAsync(fixture.Server);

        Assert.Equal(ChannelKind.Commands, commands.Channel);
        Assert.Equal(1, TestSessions.ReadValue(commands.Payload));
        Assert.Equal(ChannelKind.Bulk, bulk.Channel);
        Assert.Equal(3, TestSessions.ReadValue(bulk.Payload));
    }

    [Fact]
    public async Task OrderedDuplicates_AreSuppressedAndNotCountedAsLoss()
    {
        var options = new LoopbackNetworkOptions
        {
            DuplicationPermille = 1000,
            FaultSeed = 0x5EED_3001,
            Snapshots = new ChannelQueueOptions(16, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        const int Count = 5;

        for (var value = 0; value < Count; value++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(value),
                TestSessions.Send(ChannelKind.Snapshots, DeliveryMode.ReliableOrdered),
                TestContext.Current.CancellationToken
            );
        }

        fixture.Network.Pump(TimeSpan.Zero);
        fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        await fixture.Client.CloseAsync(TransportCloseReason.Normal);

        var values = (await TestSessions.DrainAsync(fixture.Server))
            .Select(result => TestSessions.ReadValue(result.Payload))
            .ToArray();

        Assert.Equal(Enumerable.Range(0, Count), values);
        Assert.Equal(0, fixture.Server.Metrics.PacketsLost);
        Assert.True(
            fixture.Server.Metrics.PacketsDeduplicated > 0,
            "Suppressed duplicates must be counted apart from loss."
        );
        Assert.Contains(fixture.Network.Trace.Entries, entry => entry.Event == TransportTraceEvent.SuppressedDuplicate);
    }

    [Fact]
    public async Task SequencedDuplicateOfTheNewestPayload_IsSuppressedWithoutCountingAsLoss()
    {
        var options = new LoopbackNetworkOptions
        {
            DuplicationPermille = 1000,
            FaultSeed = 0x5EED_3002,
            Bulk = new ChannelQueueOptions(16, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        await fixture.Client.SendAsync(
            TestSessions.Payload(1),
            TestSessions.Send(ChannelKind.Bulk, DeliveryMode.UnreliableSequenced),
            TestContext.Current.CancellationToken
        );

        fixture.Network.Pump(TimeSpan.Zero);
        fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        await fixture.Client.CloseAsync(TransportCloseReason.Normal);

        var received = await TestSessions.DrainAsync(fixture.Server);

        Assert.Single(received);
        Assert.Equal(1, TestSessions.ReadValue(received[0].Payload));
        Assert.Equal(0, fixture.Server.Metrics.PacketsLost);
        Assert.Equal(1, fixture.Server.Metrics.PacketsDeduplicated);
    }
}
