using CryBits.Core.Time;

namespace CryBits.Core.Tests.Time;

public sealed class TickTests
{
    [Fact]
    public void NextAndPrevious_AreSymmetric()
    {
        var tick = new Tick(42);

        Assert.Equal(tick, tick.Next.Previous);
        Assert.Equal(43, tick.Next.Value);
    }

    [Fact]
    public void Previous_OnZero_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Tick.Zero.Previous);
    }

    [Fact]
    public void CompareTo_OrdersByValue()
    {
        Assert.True(new Tick(1).CompareTo(new Tick(2)) < 0);
        Assert.Equal(0, new Tick(2).CompareTo(new Tick(2)));
    }

    [Fact]
    public void Zero_IsTheFirstTick()
    {
        Assert.Equal(0, Tick.Zero.Value);
        Assert.Equal(Tick.Zero, new Tick(0));
        Assert.Equal(Tick.Zero, new Tick(5).Previous.Previous.Previous.Previous.Previous);
    }

    [Fact]
    public void ToString_FormatsTickNumber()
    {
        Assert.Equal("tick:42", new Tick(42).ToString());
    }
}
