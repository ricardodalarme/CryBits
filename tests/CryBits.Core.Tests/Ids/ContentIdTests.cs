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
    public void New_ProducesDistinctIdentities()
    {
        Assert.NotEqual(ContentId<ItemDefinition>.New(), ContentId<ItemDefinition>.New());
    }

    [Fact]
    public void New_ProducesDistinctIdentitiesAcrossMarkers()
    {
        Assert.NotEqual(ContentId<ItemDefinition>.New().Value, ContentId<NpcDefinition>.New().Value);
    }

    [Fact]
    public void MarkerType_IsPartOfTheIdentityTypeAndItsComparableSurface()
    {
        var guid = Guid.CreateVersion7();
        var itemId = new ContentId<ItemDefinition>(guid);
        var npcId = new ContentId<NpcDefinition>(guid);

        // The marker is inferred from the identity, so this test stops compiling if ContentId
        // stops being generic over the definition kind.
        Assert.Equal(typeof(ItemDefinition), MarkerTypeOf(itemId));
        Assert.Equal(typeof(NpcDefinition), MarkerTypeOf(npcId));

        // Phantom typing is a type-level guarantee: each closed identity is a distinct type whose
        // comparison surface is closed over its own marker and cannot be substituted for another.
        Assert.NotEqual(typeof(ContentId<ItemDefinition>), typeof(ContentId<NpcDefinition>));
        Assert.Equal(typeof(ItemDefinition), typeof(ContentId<ItemDefinition>).GetGenericArguments()[0]);
        Assert.Equal(typeof(NpcDefinition), typeof(ContentId<NpcDefinition>).GetGenericArguments()[0]);
        Assert.Contains(
            typeof(IComparable<ContentId<ItemDefinition>>),
            typeof(ContentId<ItemDefinition>).GetInterfaces()
        );
        Assert.DoesNotContain(
            typeof(IComparable<ContentId<NpcDefinition>>),
            typeof(ContentId<ItemDefinition>).GetInterfaces()
        );

        // The runtime payload stays a plain Guid, so the marker costs nothing at runtime.
        Assert.Equal(guid, itemId.Value);
        Assert.Equal(guid, npcId.Value);
    }

    private static Type MarkerTypeOf<T>(ContentId<T> _) => typeof(T);

    private sealed class ItemDefinition { }

    private sealed class NpcDefinition { }
}
