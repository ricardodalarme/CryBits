using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Diagnostics;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests.Transport;

/// <summary>
/// Covers fragment reassembly: bounded state, whole-message drops, and reliable repair.
/// </summary>
public sealed class ReassemblyTests
{
    [Fact]
    public async Task ReliableMultiFragmentMessage_ReassemblesAfterFragmentRetransmit()
    {
        var options = new LoopbackNetworkOptions
        {
            MaxTransmissionUnit = 64,
            LossPermille = 250,
            MaxTransmissionAttempts = 16,
            FaultSeed = 0x5EED_1001,
            Commands = new ChannelQueueOptions(8, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var payload = TestSessions.Payload(17, length: 200);

        await fixture.Client.SendAsync(
            payload,
            TestSessions.Send(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
            TestContext.Current.CancellationToken
        );

        for (var pump = 0; pump < 200; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(2));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var received = await TestSessions.DrainAsync(fixture.Server);

        var result = Assert.Single(received);
        Assert.Equal(payload, result.Payload.ToArray());
        Assert.Contains(fixture.Network.Trace.Entries, entry => entry.Event == TransportTraceEvent.Retransmitted);
        Assert.Equal(0, fixture.Server.Metrics.PacketsLost);
    }

    [Fact]
    public async Task FragmentGapsAcrossInterleavedMessages_NeverDeliverCorruption()
    {
        var options = new LoopbackNetworkOptions
        {
            MaxTransmissionUnit = 32,
            Latency = TimeSpan.FromMilliseconds(2),
            Jitter = TimeSpan.FromMilliseconds(8),
            ReorderPermille = 400,
            ReorderDelay = TimeSpan.FromMilliseconds(4),
            LossPermille = 300,
            FaultSeed = 0x5EED_1002,
            Bulk = new ChannelQueueOptions(64, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        const int Count = 20;
        const int Length = 96;

        for (var value = 0; value < Count; value++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(value, Length),
                TestSessions.Send(ChannelKind.Bulk, DeliveryMode.Unreliable),
                TestContext.Current.CancellationToken
            );
        }

        for (var pump = 0; pump < 80; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var received = await TestSessions.DrainAsync(fixture.Server);

        Assert.NotEmpty(received);
        Assert.True(received.Count < Count, "The scenario must actually lose messages with fragment gaps.");

        foreach (var result in received)
        {
            AssertPayloadIntegrity(result.Payload, Length);
        }

        Assert.Equal(0, fixture.Server.Metrics.PacketsLost);
        Assert.Equal(0, fixture.ServerSession.PendingReassemblyCount);
    }

    [Fact]
    public async Task ManyLossyFragments_KeepReassemblyStateBounded()
    {
        const int Capacity = 32;
        var options = new LoopbackNetworkOptions
        {
            MaxTransmissionUnit = 32,
            Latency = TimeSpan.FromMilliseconds(2),
            Jitter = TimeSpan.FromMilliseconds(8),
            ReorderPermille = 300,
            ReorderDelay = TimeSpan.FromMilliseconds(4),
            LossPermille = 350,
            FaultSeed = 0x5EED_1003,
            Bulk = new ChannelQueueOptions(Capacity, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var received = new List<TransportReceiveResult>();
        var maxAssemblies = 0;
        var value = 0;
        const int Length = 96;

        for (var message = 0; message < 200; message++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(value++, Length),
                TestSessions.Send(ChannelKind.Bulk, DeliveryMode.Unreliable),
                TestContext.Current.CancellationToken
            );

            // Pump after every send so the bounded send queue never stalls the test thread: the
            // reachable state is exactly what the network would hold in a real single-threaded loop.
            fixture.Network.Pump(TimeSpan.FromMilliseconds(1));
            maxAssemblies = Math.Max(maxAssemblies, fixture.ServerSession.PendingReassemblyCount);

            if (message % 8 == 7)
            {
                received.AddRange(await TestSessions.DrainAvailableAsync(fixture.Server));
            }
        }

        for (var pump = 0; pump < 40; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        received.AddRange(await TestSessions.DrainAsync(fixture.Server));

        Assert.True(
            maxAssemblies <= Capacity,
            $"Reassembly state reached {maxAssemblies} messages for a window of {Capacity}."
        );
        Assert.Equal(0, fixture.ServerSession.PendingReassemblyCount);

        foreach (var result in received)
        {
            AssertPayloadIntegrity(result.Payload, Length);
        }
    }

    [Fact]
    public async Task OversizedMessage_IsRejectedAsMalformedWithoutGrowingAssemblyState()
    {
        var options = new LoopbackNetworkOptions
        {
            MaxTransmissionUnit = 256,
            Bulk = new ChannelQueueOptions(4, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var payload = TestSessions.Payload(3, length: (1 << 20) + 1);

        await fixture.Client.SendAsync(
            payload,
            TestSessions.Send(ChannelKind.Bulk, DeliveryMode.Unreliable),
            TestContext.Current.CancellationToken
        );

        fixture.Network.Pump(TimeSpan.Zero);
        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var received = await TestSessions.DrainAsync(fixture.Server);

        Assert.Empty(received);
        Assert.Equal(0, fixture.ServerSession.PendingReassemblyCount);
        Assert.Contains(fixture.Network.Trace.Entries, entry => entry.Event == TransportTraceEvent.Malformed);
        Assert.True(fixture.Server.Metrics.PacketsLost > 0);
    }

    private static void AssertPayloadIntegrity(ReadOnlyMemory<byte> payload, int length)
    {
        Assert.Equal(length, payload.Length);

        var value = TestSessions.ReadValue(payload);

        for (var index = 4; index < payload.Length; index++)
        {
            Assert.Equal((byte)value, payload.Span[index]);
        }
    }
}
