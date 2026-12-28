using CryBits.Networking.Abstractions;
using CryBits.Server.Sessions.Commands;

namespace CryBits.Server.Tests.Sessions.Commands;

/// <summary>Verifies the process-global command ingress read/write contract.</summary>
public sealed class SessionCommandQueueTests
{
    private static SessionCommand Command(SessionId session, uint sequence, byte tag = 0) =>
        new(session, ChannelKind.Commands, sequence, new byte[] { tag });

    [Fact]
    public void Enqueue_preserves_arrival_order_and_rejects_overflow()
    {
        var queue = new SessionCommandQueue(3);
        var session = new SessionId(Guid.CreateVersion7());

        Assert.True(queue.TryEnqueue(Command(session, 0, 1)));
        Assert.True(queue.TryEnqueue(Command(session, 1, 2)));
        Assert.True(queue.TryEnqueue(Command(session, 2, 3)));
        Assert.False(queue.TryEnqueue(Command(session, 3, 4)));
        Assert.Equal(3, queue.Count);

        Assert.True(queue.TryDequeue(out var first));
        Assert.True(queue.TryDequeue(out var second));
        Assert.True(queue.TryDequeue(out var third));
        Assert.False(queue.TryDequeue(out _));

        Assert.Equal([0u, 1u, 2u], [first.Sequence, second.Sequence, third.Sequence]);
        Assert.Equal(new byte[] { 1 }, first.Payload.ToArray());
    }

    [Fact]
    public void Filtered_dequeue_returns_one_session_and_leaves_others_ordered()
    {
        var queue = new SessionCommandQueue(8);
        var first = new SessionId(Guid.CreateVersion7());
        var second = new SessionId(Guid.CreateVersion7());

        Assert.True(queue.TryEnqueue(Command(first, 0, 10)));
        Assert.True(queue.TryEnqueue(Command(second, 0, 20)));
        Assert.True(queue.TryEnqueue(Command(first, 1, 11)));
        Assert.True(queue.TryEnqueue(Command(second, 1, 21)));

        Assert.True(queue.TryDequeue(first, out var firstA));
        Assert.True(queue.TryDequeue(first, out var firstB));
        Assert.False(queue.TryDequeue(first, out _));
        Assert.Equal([0u, 1u], [firstA.Sequence, firstB.Sequence]);
        Assert.Equal(2, queue.Count);

        Assert.True(queue.TryDequeue(second, out var secondA));
        Assert.True(queue.TryDequeue(second, out var secondB));
        Assert.Equal([0u, 1u], [secondA.Sequence, secondB.Sequence]);
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public async Task Filtered_read_waits_for_its_session_without_dropping_others()
    {
        var queue = new SessionCommandQueue(4);
        var first = new SessionId(Guid.CreateVersion7());
        var second = new SessionId(Guid.CreateVersion7());

        Assert.True(queue.TryEnqueue(Command(second, 0, 20)));

        var read = queue.ReadAsync(first, TestContext.Current.CancellationToken).AsTask();
        Assert.False(read.IsCompleted);

        Assert.True(queue.TryEnqueue(Command(first, 0, 10)));
        var command = await read;

        Assert.NotNull(command);
        Assert.Equal(first, command!.Value.SessionId);
        Assert.Equal(1, queue.Count);
        Assert.True(queue.TryDequeue(second, out var remaining));
        Assert.Equal(second, remaining.SessionId);
    }

    [Fact]
    public async Task A_second_concurrent_reader_is_rejected()
    {
        var queue = new SessionCommandQueue(2);
        var first = queue.ReadAsync(TestContext.Current.CancellationToken).AsTask();

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await queue.ReadAsync(TestContext.Current.CancellationToken)
        );

        queue.Complete();
        Assert.Null(await first);
    }

    [Fact]
    public async Task Complete_releases_a_blocked_reader_and_reopens_no_new_work()
    {
        var queue = new SessionCommandQueue(2);
        var session = new SessionId(Guid.CreateVersion7());
        var read = queue.ReadAsync(session, TestContext.Current.CancellationToken).AsTask();
        Assert.False(read.IsCompleted);

        queue.Complete();

        Assert.Null(await read.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.False(queue.TryEnqueue(Command(session, 0)));
        Assert.Null(await queue.ReadAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Completed_queue_drains_everything_then_returns_null()
    {
        var queue = new SessionCommandQueue(2);
        var session = new SessionId(Guid.CreateVersion7());
        Assert.True(queue.TryEnqueue(Command(session, 0)));
        queue.Complete();

        Assert.NotNull(await queue.ReadAsync(TestContext.Current.CancellationToken));
        Assert.Null(await queue.ReadAsync(TestContext.Current.CancellationToken));
        Assert.False(queue.TryEnqueue(Command(session, 1)));
    }
}
