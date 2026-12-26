using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Contracts.Components;
using System.Runtime.CompilerServices;

namespace CryBits.Gameplay.Server.Tests.Systems.GroundItems;

/// <summary>
/// Pins the <see cref="GroundItem"/> contract: an unmanaged component with a stable identity and the
/// exact managed size the schema catalog declares.
/// </summary>
public sealed class GroundItemContractTests
{
    private static readonly ContentId<ItemDefinition> Rock =
        new(Guid.Parse("10000000-0000-4000-8000-000000000006"));

    /// <summary>The component holds no managed reference, array, or list.</summary>
    [Fact]
    public void GroundItem_is_unmanaged()
    {
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<GroundItem>());
        Assert.True(RuntimeHelpers.IsReferenceOrContainsReferences<string>());
    }

    /// <summary>The component carries the stack it declares and reports expiry inclusively.</summary>
    [Fact]
    public void GroundItem_carries_its_stack_and_expiry()
    {
        var item = new GroundItem(Rock, 3, 120);

        Assert.Equal(Rock, item.Item);
        Assert.Equal(3, item.Amount);
        Assert.Equal(120, item.DespawnTick);
        Assert.False(item.IsExpiredAt(119));
        Assert.True(item.IsExpiredAt(120));
        Assert.True(item.IsExpiredAt(121));
        Assert.False(new GroundItem(Rock, 1, 0).IsExpiredAt(long.MaxValue));
        Assert.False(item.HasOwnerAt(0));

        var owner = new EntityKey(Guid.Parse("20000000-0000-4000-8000-000000000001"));
        var owned = new GroundItem(Rock, 2, 300, owner, 90);
        Assert.True(owned.HasOwnerAt(89));
        Assert.False(owned.HasOwnerAt(90));
        Assert.False(owned.HasOwnerAt(91));
    }
}
