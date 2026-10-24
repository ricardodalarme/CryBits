using CryBits.Audio;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests.Audio;

/// <summary>The fixed-budget channel allocator.</summary>
public sealed class AudioChannelPoolTests
{
    private static readonly AssetId First = AssetId.New();
    private static readonly AssetId Second = AssetId.New();
    private static readonly AssetId Third = AssetId.New();

    [Fact]
    public void Acquire_ReusesTheLowestFreeChannel()
    {
        var pool = new AudioChannelPool(2);
        AudioChannelAcquisition first = pool.Acquire(First, loop: false, maxInstances: 1);
        pool.Release(first.Channel);

        AudioChannelAcquisition second = pool.Acquire(Second, loop: false, maxInstances: 1);

        Assert.Equal(0, second.Channel);
        Assert.False(second.Evicted);
        Assert.Equal(1, pool.ActiveCount);
    }

    [Fact]
    public void Acquire_WhenFull_EvictsTheOldestNonLoopingChannel()
    {
        var pool = new AudioChannelPool(2);
        pool.Acquire(First, loop: false, maxInstances: 1);
        pool.Acquire(Second, loop: false, maxInstances: 1);

        AudioChannelAcquisition third = pool.Acquire(Third, loop: false, maxInstances: 1);

        Assert.True(third.Success);
        Assert.Equal(0, third.Channel);
        Assert.Equal(0, third.EvictedChannel);
        Assert.Equal(Third, pool.AssetAt(0));
        Assert.Equal(Second, pool.AssetAt(1));
        Assert.Equal(2, pool.ActiveCount);
    }

    [Fact]
    public void Acquire_NeverEvictsALoopingChannel()
    {
        var pool = new AudioChannelPool(2);
        pool.Acquire(First, loop: true, maxInstances: 1);
        pool.Acquire(Second, loop: false, maxInstances: 1);

        AudioChannelAcquisition third = pool.Acquire(Third, loop: false, maxInstances: 1);

        Assert.True(third.Success);
        Assert.Equal(1, third.EvictedChannel);
        Assert.Equal(First, pool.AssetAt(0));
        Assert.Equal(Third, pool.AssetAt(1));
    }

    [Fact]
    public void Acquire_WhenEveryChannelLoops_RefusesTheRequest()
    {
        var pool = new AudioChannelPool(2);
        pool.Acquire(First, loop: true, maxInstances: 1);
        pool.Acquire(Second, loop: true, maxInstances: 1);

        AudioChannelAcquisition third = pool.Acquire(Third, loop: false, maxInstances: 1);

        Assert.False(third.Success);
        Assert.Equal(-1, third.Channel);
        Assert.Equal(2, pool.ActiveCount);
    }

    [Fact]
    public void Acquire_EnforcesThePerAssetInstanceCap()
    {
        var pool = new AudioChannelPool(4);
        Assert.True(pool.Acquire(First, loop: false, maxInstances: 2).Success);
        Assert.True(pool.Acquire(First, loop: false, maxInstances: 2).Success);

        AudioChannelAcquisition third = pool.Acquire(First, loop: false, maxInstances: 2);

        Assert.False(third.Success);
        Assert.Equal(2, pool.ActiveCount);
    }

    [Fact]
    public void Acquire_DoesNotCountAnotherAssetAgainstTheCap()
    {
        var pool = new AudioChannelPool(4);
        pool.Acquire(First, loop: false, maxInstances: 1);

        AudioChannelAcquisition second = pool.Acquire(Second, loop: false, maxInstances: 1);

        Assert.True(second.Success);
        Assert.Equal(1, second.Channel);
    }

    [Fact]
    public void Release_MarksTheChannelFree()
    {
        var pool = new AudioChannelPool(1);
        AudioChannelAcquisition acquisition = pool.Acquire(First, loop: true, maxInstances: 1);

        pool.Release(acquisition.Channel);

        Assert.False(pool.IsActive(acquisition.Channel));
        Assert.Equal(AssetId.Empty, pool.AssetAt(acquisition.Channel));
        Assert.Equal(0, pool.ActiveCount);
    }

    [Fact]
    public void Release_IgnoresOutOfRangeAndFreeChannels()
    {
        var pool = new AudioChannelPool(1);

        pool.Release(-1);
        pool.Release(4);
        pool.Release(0);

        Assert.Equal(0, pool.ActiveCount);
    }

    [Fact]
    public void ReleaseAll_FreesEveryChannel()
    {
        var pool = new AudioChannelPool(3);
        pool.Acquire(First, loop: true, maxInstances: 1);
        pool.Acquire(Second, loop: false, maxInstances: 1);

        pool.ReleaseAll();

        Assert.Equal(0, pool.ActiveCount);
        Assert.False(pool.IsActive(0));
        Assert.False(pool.IsActive(1));
    }

    [Fact]
    public void Acquire_RejectsAnEmptyAssetOrNonPositiveCap()
    {
        var pool = new AudioChannelPool(1);

        Assert.Throws<ArgumentException>(() => pool.Acquire(AssetId.Empty, loop: false, maxInstances: 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.Acquire(First, loop: false, maxInstances: 0));
    }

    [Fact]
    public void Acquire_ReassignsAStaleTokenSoItCannotBeReleased()
    {
        var pool = new AudioChannelPool(1);
        AudioChannelAcquisition first = pool.Acquire(First, loop: false, maxInstances: 1);
        AudioChannelAcquisition second = pool.Acquire(Second, loop: false, maxInstances: 1);

        Assert.True(second.Evicted);
        Assert.NotEqual(first.Token, second.Token);
        Assert.False(pool.Release(second.Channel, first.Token));
        Assert.True(pool.IsActive(second.Channel));
        Assert.Equal(Second, pool.AssetAt(second.Channel));
        Assert.True(pool.Release(second.Channel, second.Token));
        Assert.False(pool.IsActive(second.Channel));
    }

    [Fact]
    public void Constructor_RequiresAPositiveCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioChannelPool(0));
    }
}
