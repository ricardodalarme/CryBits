using CryBits.Core.Ids;

namespace CryBits.Core.Tests.Ids;

public sealed class EntityKeyTests
{
    [Fact]
    public void Empty_IsTheDefaultGuid()
    {
        Assert.True(EntityKey.Empty.IsEmpty);
        Assert.Equal(Guid.Empty, EntityKey.Empty.Value);
        Assert.True(default(EntityKey).IsEmpty);
    }

    [Fact]
    public void New_CreatesNonEmptyVersion7Guid()
    {
        GuidIdAssertions.AssertVersion7(EntityKey.New().Value);
    }

    [Fact]
    public void CompareTo_OrdersByGuidValue()
    {
        var first = new EntityKey(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var second = new EntityKey(Guid.Parse("00000000-0000-0000-0000-000000000002"));

        Assert.True(first.CompareTo(second) < 0);
        Assert.Equal(0, first.CompareTo(new EntityKey(first.Value)));
    }

    [Fact]
    public void New_ProducesDistinctKeys()
    {
        Assert.NotEqual(EntityKey.New(), EntityKey.New());
    }
}
