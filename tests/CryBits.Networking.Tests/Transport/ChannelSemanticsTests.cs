using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;
using CryBits.Networking.Diagnostics;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests.Transport;

public sealed class ChannelSemanticsTests
{
    [Fact]
    public async Task ReliableOrdered_DeliversEveryPayloadOnceInSendOrder_DespiteLoss()
    {
        var options = new LoopbackNetworkOptions
        {
            LossPermille = 250,
            FaultSeed = 0x5EED_0001,
            Commands = new ChannelQueueOptions(64, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        const int Count = 20;

        for (var index = 0; index < Count; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Commands, DeliveryMode.ReliableOrdered),
                TestContext.Current.CancellationToken
            );
        }

        for (var pump = 0; pump < 40; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var received = await TestSessions.DrainAsync(fixture.Server);

        Assert.Equal(Count, received.Count);
        Assert.Equal(Enumerable.Range(0, Count), received.Select(result => TestSessions.ReadValue(result.Payload)));
        Assert.True(fixture.Client.Metrics.PacketsLost > 0, "The scenario must actually lose packets.");
        Assert.Contains(fixture.Network.Trace.Entries, entry => entry.Event == TransportTraceEvent.Retransmitted);
    }

    [Fact]
    public async Task ReliableUnordered_DeliversEveryPayloadExactlyOnce_DespiteLossAndDuplication()
    {
        var options = new LoopbackNetworkOptions
        {
            LossPermille = 200,
            DuplicationPermille = 300,
            FaultSeed = 0x5EED_0002,
            Snapshots = new ChannelQueueOptions(64, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        const int Count = 20;

        for (var index = 0; index < Count; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Snapshots, DeliveryMode.ReliableUnordered),
                TestContext.Current.CancellationToken
            );
        }

        for (var pump = 0; pump < 40; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var received = await TestSessions.DrainAsync(fixture.Server);
        var values = received.Select(result => TestSessions.ReadValue(result.Payload)).ToArray();

        Assert.Equal(Count, values.Length);
        Assert.Equal(Count, values.Distinct().Count());
        Assert.Equal(Enumerable.Range(0, Count), values.Order());
        Assert.Contains(fixture.Network.Trace.Entries, entry => entry.Event == TransportTraceEvent.Duplicated);
    }

    [Fact]
    public async Task UnreliableSequenced_DropsStalePayloads()
    {
        var options = new LoopbackNetworkOptions
        {
            Jitter = TimeSpan.FromMilliseconds(15),
            ReorderPermille = 1000,
            ReorderDelay = TimeSpan.FromMilliseconds(10),
            FaultSeed = 0x5EED_0003,
            Bulk = new ChannelQueueOptions(64, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        const int Count = 20;

        for (var index = 0; index < Count; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Bulk, DeliveryMode.UnreliableSequenced),
                TestContext.Current.CancellationToken
            );
        }

        for (var pump = 0; pump < 20; pump++)
        {
            fixture.Network.Pump(TimeSpan.FromMilliseconds(5));
        }

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        var received = await TestSessions.DrainAsync(fixture.Server);
        var values = received.Select(result => TestSessions.ReadValue(result.Payload)).ToArray();

        Assert.NotEmpty(values);
        Assert.True(values.Length <= Count);

        for (var index = 1; index < values.Length; index++)
        {
            Assert.True(
                values[index] > values[index - 1],
                $"Sequence regressed: {values[index]} followed {values[index - 1]}."
            );
        }

        Assert.True(fixture.Server.Metrics.PacketsLost > 0, "Stale sequenced payloads must count as lost.");
    }

    [Fact]
    public async Task Unreliable_DeliversEveryPayloadWhenTheLinkIsPerfect()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        for (var index = 0; index < 5; index++)
        {
            await fixture.Client.SendAsync(
                TestSessions.Payload(index),
                TestSessions.Send(ChannelKind.Control, DeliveryMode.Unreliable),
                TestContext.Current.CancellationToken
            );
        }

        fixture.Network.Pump(TimeSpan.Zero);

        for (var index = 0; index < 5; index++)
        {
            var result = await TestSessions.ReceiveAsync(fixture.Server);
            Assert.Equal(index, TestSessions.ReadValue(result.Payload));
        }
    }

    [Fact]
    public async Task BulkTraffic_DoesNotBlockControlOrCommands()
    {
        var options = new LoopbackNetworkOptions
        {
            Bulk = new ChannelQueueOptions(2, BackpressurePolicy.Await),
            Control = new ChannelQueueOptions(8, BackpressurePolicy.Await),
            Commands = new ChannelQueueOptions(8, BackpressurePolicy.Await),
        };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var bulkOptions = TestSessions.Send(ChannelKind.Bulk, DeliveryMode.ReliableOrdered);

        await fixture.Client.SendAsync(TestSessions.Payload(1), bulkOptions, TestContext.Current.CancellationToken);
        await fixture.Client.SendAsync(TestSessions.Payload(2), bulkOptions, TestContext.Current.CancellationToken);

        var blockedBulk = fixture
            .Client.SendAsync(TestSessions.Payload(3), bulkOptions, TestContext.Current.CancellationToken)
            .AsTask();
        Assert.False(blockedBulk.IsCompleted, "The third bulk payload must wait for the saturated bulk queue.");

        await fixture.Client.SendAsync(
            TestSessions.Payload(10),
            TestSessions.Send(ChannelKind.Control),
            TestContext.Current.CancellationToken
        );
        await fixture.Client.SendAsync(
            TestSessions.Payload(11),
            TestSessions.Send(ChannelKind.Commands),
            TestContext.Current.CancellationToken
        );

        fixture.Network.Pump(TimeSpan.Zero);

        var control = await TestSessions.ReceiveAsync(fixture.Server);
        var commands = await TestSessions.ReceiveAsync(fixture.Server);

        Assert.Equal(ChannelKind.Control, control.Channel);
        Assert.Equal(10, TestSessions.ReadValue(control.Payload));
        Assert.Equal(ChannelKind.Commands, commands.Channel);
        Assert.Equal(11, TestSessions.ReadValue(commands.Payload));

        await blockedBulk.WaitAsync(TestSessions.Timeout, TestContext.Current.CancellationToken);

        var bulk = await TestSessions.ReceiveAsync(fixture.Server);
        Assert.Equal(ChannelKind.Bulk, bulk.Channel);
        Assert.Equal(1, TestSessions.ReadValue(bulk.Payload));

        Assert.Equal(2, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));

        fixture.Network.Pump(TimeSpan.Zero);

        Assert.Equal(3, TestSessions.ReadValue((await TestSessions.ReceiveAsync(fixture.Server)).Payload));
    }

    [Fact]
    public async Task Channels_KeepIndependentSequenceNumbers()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        await fixture.Client.SendAsync(
            TestSessions.Payload(1),
            TestSessions.Send(ChannelKind.Control),
            TestContext.Current.CancellationToken
        );
        await fixture.Client.SendAsync(
            TestSessions.Payload(2),
            TestSessions.Send(ChannelKind.Bulk),
            TestContext.Current.CancellationToken
        );
        await fixture.Client.SendAsync(
            TestSessions.Payload(3),
            TestSessions.Send(ChannelKind.Control),
            TestContext.Current.CancellationToken
        );

        fixture.Network.Pump(TimeSpan.Zero);

        var controlSequences = fixture
            .Network.Trace.Entries.Where(entry =>
                entry.Event == TransportTraceEvent.Scheduled && entry.Channel == ChannelKind.Control
            )
            .Select(entry => entry.Sequence)
            .ToArray();
        var bulkSequences = fixture
            .Network.Trace.Entries.Where(entry =>
                entry.Event == TransportTraceEvent.Scheduled && entry.Channel == ChannelKind.Bulk
            )
            .Select(entry => entry.Sequence)
            .ToArray();

        Assert.Equal([1u, 2u], controlSequences);
        Assert.Equal([1u], bulkSequences);
    }

    [Fact]
    public async Task Close_IsIdempotent_AndRecordsOneCloseEvent()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        await fixture.Client.CloseAsync(TransportCloseReason.Normal);
        await fixture.Client.CloseAsync(TransportCloseReason.NetworkError);

        Assert.Single(fixture.Network.Trace.Entries, entry =>
            entry.Event == TransportTraceEvent.Closed && entry.Session == fixture.Client.Id
        );
        Assert.True(((LoopbackSession)fixture.Client).IsClosed);
        Assert.True(((LoopbackSession)fixture.Server).IsClosed);
    }

    [Fact]
    public async Task Receive_AfterClose_ReportsClosedWithoutHanging()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        await fixture.Server.CloseAsync(TransportCloseReason.Timeout);
        var result = await TestSessions.ReceiveAsync(fixture.Server);

        Assert.False(result.Success);
        Assert.Equal(TransportErrorCode.Closed, result.Error!.Value.Code);
    }

    [Fact]
    public async Task Receive_ReturnsQueuedPayloadsBeforeReportingClosed()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        await fixture.Client.SendAsync(
            TestSessions.Payload(7),
            TestSessions.Send(ChannelKind.Commands),
            TestContext.Current.CancellationToken
        );
        fixture.Network.Pump(TimeSpan.Zero);

        await fixture.Client.CloseAsync(TransportCloseReason.Normal);

        var payload = await TestSessions.ReceiveAsync(fixture.Server);
        var closed = await TestSessions.ReceiveAsync(fixture.Server);

        Assert.True(payload.Success);
        Assert.Equal(7, TestSessions.ReadValue(payload.Payload));
        Assert.False(closed.Success);
        Assert.Equal(TransportErrorCode.Closed, closed.Error!.Value.Code);
    }

    [Fact]
    public async Task Send_AfterClose_ReportsClosed()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();

        await fixture.Client.CloseAsync(TransportCloseReason.ProtocolError);

        var error = await Assert.ThrowsAsync<TransportException>(async () =>
            await fixture.Client.SendAsync(
                TestSessions.Payload(1),
                TestSessions.Send(ChannelKind.Control),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(TransportErrorCode.Closed, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task Disconnect_DuringSend_CompletesTheWaitingSendWithClosed()
    {
        var options = new LoopbackNetworkOptions { Bulk = new ChannelQueueOptions(1, BackpressurePolicy.Await) };

        await using var fixture = await LoopbackFixture.CreateAsync(options);
        var bulkOptions = TestSessions.Send(ChannelKind.Bulk);

        await fixture.Client.SendAsync(TestSessions.Payload(1), bulkOptions, TestContext.Current.CancellationToken);
        var blocked = fixture
            .Client.SendAsync(TestSessions.Payload(2), bulkOptions, TestContext.Current.CancellationToken)
            .AsTask();
        Assert.False(blocked.IsCompleted);

        await fixture.Client.CloseAsync(TransportCloseReason.NetworkError);

        var error = await Assert.ThrowsAsync<TransportException>(() =>
            blocked.WaitAsync(TestSessions.Timeout, TestContext.Current.CancellationToken)
        );
        Assert.Equal(TransportErrorCode.Closed, error.TransportErrorValue.Code);
    }

    [Fact]
    public async Task Receive_HonorsCancellation()
    {
        await using var fixture = await LoopbackFixture.CreateAsync();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var pending = fixture.Server.ReceiveAsync(cancellation.Token).AsTask();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pending.WaitAsync(TestSessions.Timeout, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task Accept_HonorsCancellation()
    {
        var network = new LoopbackNetwork();
        await using var listener = network.CreateListener(new TransportAddress("127.0.0.1", 47200));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var pending = listener.AcceptAsync(cancellation.Token).AsTask();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pending.WaitAsync(TestSessions.Timeout, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task ListenerDispose_ClosesAcceptedButUnclaimedSessions()
    {
        var network = new LoopbackNetwork();
        var address = new TransportAddress("127.0.0.1", 47300);
        var listener = network.CreateListener(address);
        await using var client = network.CreateClient();
        var session = await client.ConnectAsync(address, TestContext.Current.CancellationToken);

        await listener.DisposeAsync();

        var error = await Assert.ThrowsAsync<TransportException>(async () =>
            await session.SendAsync(
                TestSessions.Payload(1),
                TestSessions.Send(ChannelKind.Control),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(TransportErrorCode.Closed, error.TransportErrorValue.Code);
    }
}
