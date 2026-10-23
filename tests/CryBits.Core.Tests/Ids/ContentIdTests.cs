using CryBits.Core.Ids;

namespace CryBits.Core.Tests.Ids;

public sealed class ContentIdTests
{
    [Fact]
    public void Empty_IsTheDefaultGuid()
    {
        Assert.True(ContentId<ItemDefinition>.Empty.IsEmpty);
        Assert.Equal(Guid.Empty, ContentId<ItemDefinition>.Empty.Value);
        Assert.True(default(ContentId<ItemDefinition>).IsEmpty);
    }

    [Fact]
    public void New_CreatesNonEmptyVersion7Guid()
    {
        GuidIdAssertions.AssertVersion7(ContentId<ItemDefinition>.New().Value);
    }

    [Fact]
    public void CompareTo_OrdersByGuidValue()
    {
        var first = new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var second = new ContentId<ItemDefinition>(Guid.Parse("00000000-0000-0000-0000-000000000002"));

        Assert.True(first.CompareTo(second) < 0);
        Assert.Equal(0, first.CompareTo(new ContentId<ItemDefinition>(first.Value)));
    }

    [Fact]
    public void MarkerType_MakesIdentitiesIncomparableAcrossKinds()
    {
        var guid = Guid.CreateVersion7();

        Assert.NotEqual(typeof(ContentId<ItemDefinition>), typeof(ContentId<NpcDefinition>));
        Assert.Equal(guid, new ContentId<ItemDefinition>(guid).Value);
        Assert.Equal(guid, new ContentId<NpcDefinition>(guid).Value);
        Assert.NotEqual(new ContentId<ItemDefinition>(guid), new ContentId<ItemDefinition>(Guid.CreateVersion7()));
    }

    private sealed class ItemDefinition
    {
    }

    private sealed class NpcDefinition
    {
    }
}
