using CryBits.Core.Ids;

namespace CryBits.Core.Tests.Ids;

public sealed class EntityHandleTests
{
    [Fact]
    public void None_IsExplicitAndNotDefault()
    {
        Assert.True(EntityHandle.None.IsNone);
        Assert.False(default(EntityHandle).IsNone);
        Assert.NotEqual(default, EntityHandle.None);
    }

    [Fact]
    public void Generation_DistinguishesRecycledSlots()
    {
        var first = new EntityHandle(7, 1);
        var second = new EntityHandle(7, 2);

        Assert.NotEqual(first, second);
        Assert.Equal(7u, first.Index);
        Assert.Equal(2u, second.Generation);
    }

    [Fact]
    public void CompareTo_OrdersByIndexThenGeneration()
    {
        Assert.True(new EntityHandle(1, 9).CompareTo(new EntityHandle(2, 0)) < 0);
        Assert.True(new EntityHandle(2, 1).CompareTo(new EntityHandle(2, 2)) < 0);
        Assert.Equal(0, new EntityHandle(2, 2).CompareTo(new EntityHandle(2, 2)));
    }

    [Fact]
    public void ToString_FormatsIndexAndGeneration()
    {
        Assert.Equal("7:2", new EntityHandle(7, 2).ToString());
        Assert.Equal("none", EntityHandle.None.ToString());
    }

    [Fact]
    public void Default_IsAConcreteHandleForSlotZero()
    {
        var handle = default(EntityHandle);

        Assert.False(handle.IsNone);
        Assert.Equal(0u, handle.Index);
        Assert.Equal(0u, handle.Generation);
    }
}
