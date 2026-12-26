using CryBits.Contracts.GroundItems;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Contracts.Components;
using System.Runtime.CompilerServices;

namespace CryBits.Simulation.Tests.Systems.GroundItems;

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

    /// <summary>The declared catalog size matches the compiled layout.</summary>
    [Fact]
    public void GroundItem_schema_size_matches_the_compiled_layout()
    {
        var schema = ComponentSchemaCatalog.Get(ComponentId.GroundItem);

        Assert.Equal(nameof(GroundItem), schema.Name);
        Assert.Equal(Unsafe.SizeOf<GroundItem>(), schema.Size);
        Assert.Equal(56, schema.Size);
    }

    /// <summary>Identity 17 is stable and registered as replicated, non-persistent ephemeral state.</summary>
    [Fact]
    public void GroundItem_identity_and_policy_are_pinned()
    {
        Assert.Equal(17, ComponentId.GroundItem);

        var schema = ComponentSchemaCatalog.Get(ComponentId.GroundItem);
        Assert.Equal(ComponentFlags.Replicated, schema.Flags);
        Assert.False(schema.Flags.HasFlag(ComponentFlags.Persistent));
        Assert.False(schema.Flags.HasFlag(ComponentFlags.ServerOnly));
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
