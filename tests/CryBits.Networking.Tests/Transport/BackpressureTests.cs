using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests.Transport;

public sealed class BackpressureTests
{
    [Fact]
    public async Task AwaitPolicy_WaitsForASlot_AndResumesWhenTheQueueDrains()
    {
        var options = new LoopbackNetworkOptions { Bulk = new ChannelQueueOptions(1, BackpressurePolicy.Await) };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var bulkOptions = TestSessions.Send(ChannelKind.Bulk);

        await fixture.Client.SendAsync(TestSessions.Payload(1), bulkOptions, TestContext.Current.CancellationToken);
        var blocked = fixture
            .Client.SendAsync(TestSessions.Payload(2), bulkOptions, TestContext.Current.CancellationToken)
            .AsTask();

        Assert.False(blocked.IsCompleted, "A bounded queue must apply backpressure instead of growing.");

        fixture.Network.Pump(TimeSpan.Zero);
        await blocked.WaitAsync(TestSessions.Timeout, TestContext.Current.CancellationToken);
        fixture.Network.Pump(TimeSpan.Zero);

        Assert.Equal(1, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));
        fixture.Network.Pump(TimeSpan.Zero);
        Assert.Equal(2, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));
    }

    [Fact]
    public async Task RejectPolicy_ReportsBackpressureInsteadOfWaiting()
    {
        var options = new LoopbackNetworkOptions { Bulk = new ChannelQueueOptions(1, BackpressurePolicy.Reject) };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var bulkOptions = TestSessions.Send(ChannelKind.Bulk);

        await fixture.Client.SendAsync(TestSessions.Payload(1), bulkOptions, TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<TransportException>(async () =>
            await fixture.Client.SendAsync(TestSessions.Payload(2), bulkOptions, TestContext.Current.CancellationToken)
        );

        Assert.Equal(TransportErrorCode.Backpressure, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task RejectPolicy_LeavesOtherChannelsAvailable()
    {
        var options = new LoopbackNetworkOptions { Bulk = new ChannelQueueOptions(1, BackpressurePolicy.Reject) };

        await using var fixture = await LoopbackFixture.CreateAsync(options);

        await fixture.Client.SendAsync(
            TestSessions.Payload(1),
            TestSessions.Send(ChannelKind.Bulk),
            TestContext.Current.CancellationToken
        );
        await Assert.ThrowsAsync<TransportException>(async () =>
            await fixture.Client.SendAsync(
                TestSessions.Payload(2),
                TestSessions.Send(ChannelKind.Bulk),
                TestContext.Current.CancellationToken
            )
        );

        await fixture.Client.SendAsync(
            TestSessions.Payload(3),
            TestSessions.Send(ChannelKind.Control),
            TestContext.Current.CancellationToken
        );

        fixture.Network.Pump(TimeSpan.Zero);

        var control = await TestSessions.ReceiveAsync(fixture.Server);
        Assert.Equal(ChannelKind.Control, control.Channel);
        Assert.Equal(3, TestSessions.ReadValue(control.Payload));
    }

    [Fact]
    public async Task AwaitPolicy_CancellationReleasesAWaitingSend()
    {
        var options = new LoopbackNetworkOptions { Bulk = new ChannelQueueOptions(1, BackpressurePolicy.Await) };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var bulkOptions = TestSessions.Send(ChannelKind.Bulk);

        await fixture.Client.SendAsync(TestSessions.Payload(1), bulkOptions, TestContext.Current.CancellationToken);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var blocked = fixture.Client.SendAsync(TestSessions.Payload(2), bulkOptions, cancellation.Token).AsTask();
        Assert.False(blocked.IsCompleted);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            blocked.WaitAsync(TestSessions.Timeout, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task ReceiveWindow_PushesBackOnASenderWhosePeerStopsReceiving()
    {
        var options = new LoopbackNetworkOptions { Bulk = new ChannelQueueOptions(2, BackpressurePolicy.Await) };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var bulkOptions = TestSessions.Send(ChannelKind.Bulk);

        await fixture.Client.SendAsync(TestSessions.Payload(1), bulkOptions, TestContext.Current.CancellationToken);
        await fixture.Client.SendAsync(TestSessions.Payload(2), bulkOptions, TestContext.Current.CancellationToken);
        fixture.Network.Pump(TimeSpan.Zero);

        // The receive window is now full: the next two payloads stay in the send queue.
        await fixture.Client.SendAsync(TestSessions.Payload(3), bulkOptions, TestContext.Current.CancellationToken);
        await fixture.Client.SendAsync(TestSessions.Payload(4), bulkOptions, TestContext.Current.CancellationToken);
        fixture.Network.Pump(TimeSpan.Zero);

        Assert.Equal(2, fixture.Client.Metrics.PacketsSent);

        var blocked = fixture
            .Client.SendAsync(TestSessions.Payload(5), bulkOptions, TestContext.Current.CancellationToken)
            .AsTask();
        Assert.False(blocked.IsCompleted, "The sender must stall once both queues are full.");

        Assert.Equal(1, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));
        Assert.Equal(2, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));

        fixture.Network.Pump(TimeSpan.Zero);
        await blocked.WaitAsync(TestSessions.Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(3, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));
        Assert.Equal(4, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));

        fixture.Network.Pump(TimeSpan.Zero);

        Assert.Equal(5, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));
    }
}
