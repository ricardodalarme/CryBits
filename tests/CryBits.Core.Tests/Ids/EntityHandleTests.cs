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
}
