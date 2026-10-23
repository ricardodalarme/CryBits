using CryBits.Core.Ids;

namespace CryBits.Core.Tests.Ids;

public sealed class ContentRevisionTests
{
    [Fact]
    public void Empty_IsTheDefaultGuid()
    {
        Assert.True(ContentRevision.Empty.IsEmpty);
        Assert.Equal(Guid.Empty, ContentRevision.Empty.Value);
        Assert.True(default(ContentRevision).IsEmpty);
    }

    [Fact]
    public void New_CreatesNonEmptyVersion7Guid()
    {
        GuidIdAssertions.AssertVersion7(ContentRevision.New().Value);
    }

    [Fact]
    public void New_ProducesDistinctRevisions()
    {
        Assert.NotEqual(ContentRevision.New(), ContentRevision.New());
    }

    [Fact]
    public void CompareTo_OrdersByGuidValue()
    {
        var first = new ContentRevision(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var second = new ContentRevision(Guid.Parse("00000000-0000-0000-0000-000000000002"));

        Assert.True(first.CompareTo(second) < 0);
        Assert.Equal(0, first.CompareTo(new ContentRevision(first.Value)));
    }
}
