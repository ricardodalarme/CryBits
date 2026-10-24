using CryBits.Net.Quic;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// Locks the snapshot coalescing policy: one pending payload, newest wins, replacements counted.
/// </summary>
public sealed class QuicSnapshotCoalescerTests
{
    [Fact]
    public void EmptyCoalescer_HasNothingToTake()
    {
        var coalescer = new QuicSnapshotCoalescer();

        Assert.False(coalescer.HasPending);
        Assert.False(coalescer.TryTake(out _));
        Assert.Equal(0, coalescer.ReplacedCount);
    }

    [Fact]
    public void StoredPayload_IsTakenOnce()
    {
        var coalescer = new QuicSnapshotCoalescer();

        Assert.False(coalescer.TryStore(new byte[] { 1, 2, 3 }));
        Assert.True(coalescer.HasPending);
        Assert.True(coalescer.TryTake(out var payload));
        Assert.Equal(new byte[] { 1, 2, 3 }, payload);
        Assert.False(coalescer.HasPending);
        Assert.False(coalescer.TryTake(out _));
        Assert.Equal(0, coalescer.ReplacedCount);
    }

    [Fact]
    public void NewerPayload_ReplacesThePendingOne()
    {
        var coalescer = new QuicSnapshotCoalescer();

        Assert.False(coalescer.TryStore(new byte[] { 1 }));
        Assert.True(coalescer.TryStore(new byte[] { 2 }));
        Assert.True(coalescer.TryStore(new byte[] { 3 }));

        Assert.Equal(2, coalescer.ReplacedCount);
        Assert.True(coalescer.TryTake(out var payload));
        Assert.Equal(new byte[] { 3 }, payload);
    }

    [Fact]
    public void TakingThePendingPayload_StartsAFreshReplacementCount()
    {
        var coalescer = new QuicSnapshotCoalescer();

        coalescer.TryStore(new byte[] { 1 });
        Assert.True(coalescer.TryTake(out _));

        Assert.False(coalescer.TryStore(new byte[] { 2 }));
        Assert.Equal(0, coalescer.ReplacedCount);
    }

    [Fact]
    public void Clear_DiscardsThePendingPayloadWithoutCountingIt()
    {
        var coalescer = new QuicSnapshotCoalescer();

        coalescer.TryStore(new byte[] { 1 });
        coalescer.Clear();

        Assert.False(coalescer.HasPending);
        Assert.Equal(0, coalescer.ReplacedCount);
    }

    [Fact]
    public void StoredPayload_IsCopiedAwayFromTheCaller()
    {
        var coalescer = new QuicSnapshotCoalescer();
        var buffer = new byte[] { 1, 2, 3 };

        coalescer.TryStore(buffer);
        buffer[0] = 99;

        Assert.True(coalescer.TryTake(out var payload));
        Assert.Equal(new byte[] { 1, 2, 3 }, payload);
    }
}
