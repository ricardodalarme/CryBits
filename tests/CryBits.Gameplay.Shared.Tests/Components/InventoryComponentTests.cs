using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Tests.Components;

/// <summary>Verifies the item stacks and the bounded slot collections built from them.</summary>
public sealed class InventoryComponentTests
{
    private static readonly ContentId<ItemDefinition> Sword = ContentId<ItemDefinition>.New();
    private static readonly ContentId<ItemDefinition> Potion = ContentId<ItemDefinition>.New();

    /// <summary>An empty stack holds no item and no amount.</summary>
    [Fact]
    public void Item_stack_empty_holds_nothing()
    {
        Assert.True(ItemStack.Empty.IsEmpty);
        Assert.True(default(ItemStack).IsEmpty);
        Assert.True(ItemStack.Empty.Item.IsEmpty);
        Assert.Equal(0, ItemStack.Empty.Amount);
        Assert.Equal(ItemStack.Empty, default(ItemStack));
    }

    /// <summary>A stack is empty without an item or without a positive amount.</summary>
    [Fact]
    public void Item_stack_is_empty_without_item_or_amount()
    {
        Assert.False(new ItemStack(Sword, 1).IsEmpty);
        Assert.True(new ItemStack(Sword, 0).IsEmpty);
        Assert.True(new ItemStack(default, 5).IsEmpty);
    }

    /// <summary>An empty stack is canonical: zero amount and no item become the same value.</summary>
    [Fact]
    public void Item_stack_normalizes_to_a_canonical_empty()
    {
        var zeroAmount = new ItemStack(Sword, 0);
        var noItem = new ItemStack(default, 5);

        Assert.Equal(ItemStack.Empty, zeroAmount);
        Assert.Equal(ItemStack.Empty, noItem);
        Assert.True(zeroAmount.Item.IsEmpty);
        Assert.True(noItem.Item.IsEmpty);
        Assert.Equal(0, zeroAmount.Amount);
        Assert.Equal(0, noItem.Amount);
    }

    /// <summary>A negative amount is a programming error, not an empty stack.</summary>
    [Fact]
    public void Item_stack_rejects_a_negative_amount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ItemStack(Sword, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ItemStack(Sword, int.MinValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ItemStack(default, -1));
    }

    /// <summary>Replacing a slot canonicalizes an empty stack instead of storing a stray item.</summary>
    [Fact]
    public void Inventory_slot_normalizes_empty_stacks()
    {
        var zeroAmount = InventoryState.Empty.WithSlot(2, new ItemStack(Sword, 0));
        var noItem = InventoryState.Empty.WithSlot(3, new ItemStack(default, 5));

        Assert.Equal(ItemStack.Empty, zeroAmount.GetSlot(2));
        Assert.True(zeroAmount.GetSlot(2).Item.IsEmpty);
        Assert.Equal(ItemStack.Empty, noItem.GetSlot(3));
        Assert.Equal(0, zeroAmount.UsedSlotCount);
        Assert.Equal(0, noItem.UsedSlotCount);
    }

    /// <summary>An empty inventory has <see cref="InventoryState.Capacity"/> empty slots.</summary>
    [Fact]
    public void Empty_inventory_has_only_empty_slots()
    {
        var inventory = InventoryState.Empty;

        Assert.Equal(InventoryState.Capacity, inventory.Slots.Length);
        Assert.Equal(64, InventoryState.Capacity);

        foreach (var slot in inventory.Slots)
        {
            Assert.True(slot.IsEmpty);
        }
    }

    /// <summary>Replacing a slot leaves the source inventory unchanged.</summary>
    [Fact]
    public void Inventory_slots_are_immutable()
    {
        var original = InventoryState.Empty.WithSlot(3, new ItemStack(Sword, 1));
        var updated = original.WithSlot(3, new ItemStack(Potion, 2));

        Assert.Equal(new ItemStack(Sword, 1), original.GetSlot(3));
        Assert.Equal(new ItemStack(Potion, 2), updated.GetSlot(3));
        Assert.True(original.GetSlot(4).IsEmpty);
    }

    /// <summary>Two inventories with the same contents are the same value.</summary>
    [Fact]
    public void Inventory_equality_is_by_value()
    {
        var first = InventoryState.Empty
            .WithSlot(0, new ItemStack(Sword, 1))
            .WithSlot(29, new ItemStack(Potion, 4));
        var second = InventoryState.Empty
            .WithSlot(29, new ItemStack(Potion, 4))
            .WithSlot(0, new ItemStack(Sword, 1));

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    /// <summary>An amount update keeps the item and rejects negative amounts.</summary>
    [Fact]
    public void Inventory_amount_updates_are_bounded()
    {
        var inventory = InventoryState.Empty.WithSlot(1, new ItemStack(Sword, 5));
        var reduced = inventory.WithAmount(1, 2);

        Assert.Equal(new ItemStack(Sword, 5), inventory.GetSlot(1));
        Assert.Equal(new ItemStack(Sword, 2), reduced.GetSlot(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.WithAmount(1, -1));
    }

    /// <summary>An amount can never be attached to an empty slot.</summary>
    [Fact]
    public void Inventory_amount_on_an_empty_slot_is_rejected()
    {
        var inventory = InventoryState.Empty;

        Assert.Throws<InvalidOperationException>(() => inventory.WithAmount(0, 1));
        Assert.Throws<InvalidOperationException>(() => inventory.WithAmount(29, int.MaxValue));

        // Zero on an empty slot is already the empty state, so it is a safe no-op.
        Assert.Equal(inventory, inventory.WithAmount(0, 0));
    }

    /// <summary>Setting a filled slot to zero clears the slot instead of keeping an item.</summary>
    [Fact]
    public void Inventory_zero_amount_clears_a_filled_slot()
    {
        var inventory = InventoryState.Empty.WithSlot(4, new ItemStack(Sword, 5));
        var cleared = inventory.WithAmount(4, 0);

        Assert.Equal(ItemStack.Empty, cleared.GetSlot(4));
        Assert.True(cleared.GetSlot(4).Item.IsEmpty);
        Assert.Equal(0, cleared.UsedSlotCount);
        Assert.Equal(new ItemStack(Sword, 5), inventory.GetSlot(4));
    }

    /// <summary>Clearing a slot leaves every other slot untouched.</summary>
    [Fact]
    public void Inventory_clear_slot_empties_only_that_slot()
    {
        var inventory = InventoryState.Empty
            .WithSlot(0, new ItemStack(Sword, 1))
            .WithSlot(1, new ItemStack(Potion, 3));
        var cleared = inventory.ClearSlot(0);

        Assert.True(cleared.GetSlot(0).IsEmpty);
        Assert.Equal(new ItemStack(Potion, 3), cleared.GetSlot(1));
        Assert.False(inventory.GetSlot(0).IsEmpty);
    }

    /// <summary>Out-of-range inventory slots are rejected.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(64)]
    [InlineData(int.MinValue)]
    public void Inventory_slots_are_bounded(int index)
    {
        var inventory = InventoryState.Empty;

        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.GetSlot(index));
        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.WithSlot(index, ItemStack.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.WithAmount(index, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.ClearSlot(index));
    }

    /// <summary>Equipment stores one stack per defined slot, immutably.</summary>
    [Fact]
    public void Equipment_slots_are_indexed_by_slot()
    {
        var empty = EquipmentState.Empty;
        var equipped = empty;

        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            equipped = equipped.With(slot, new ItemStack(Sword, (int)slot + 1));
        }

        Assert.Equal(EquipmentState.Capacity, equipped.Slots.Length);
        Assert.Equal(16, EquipmentState.Capacity);
        Assert.Equal(6, Enum.GetValues<EquipmentSlot>().Length);

        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            Assert.Equal(new ItemStack(Sword, (int)slot + 1), equipped.Get(slot));
            Assert.True(empty.Get(slot).IsEmpty);
        }
    }

    /// <summary>Undefined equipment slots are rejected.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(64)]
    public void Equipment_slots_are_bounded(int slot)
    {
        var equipment = EquipmentState.Empty;

        Assert.Throws<ArgumentOutOfRangeException>(() => equipment.Get((EquipmentSlot)slot));
        Assert.Throws<ArgumentOutOfRangeException>(() => equipment.With((EquipmentSlot)slot, ItemStack.Empty));
    }

    /// <summary>Two equipment states with the same contents are the same value.</summary>
    [Fact]
    public void Equipment_equality_is_by_value()
    {
        var stack = new ItemStack(Sword, 1);
        var first = EquipmentState.Empty.With(EquipmentSlot.Weapon, stack);
        var second = EquipmentState.Empty.With(EquipmentSlot.Weapon, stack);

        Assert.Equal(first, second);
    }

    /// <summary>Hotbar bindings are stored per index and replaced immutably.</summary>
    [Fact]
    public void Hotbar_bindings_are_immutable()
    {
        var original = HotbarState.Empty.With(0, new HotbarSlot(Sword, SlotType.Inventory));
        var updated = original.With(0, new HotbarSlot(Potion, SlotType.Hotbar));

        Assert.Equal(HotbarState.Capacity, original.Slots.Length);
        Assert.Equal(10, HotbarState.Capacity);
        Assert.Equal(new HotbarSlot(Sword, SlotType.Inventory), original.Get(0));
        Assert.Equal(new HotbarSlot(Potion, SlotType.Hotbar), updated.Get(0));

        for (var index = 1; index < HotbarState.Capacity; index++)
        {
            Assert.True(original.Get(index).IsEmpty);
        }
    }

    /// <summary>An empty binding holds no item and defaults to the inventory slot kind.</summary>
    [Fact]
    public void Empty_hotbar_binding_is_safe()
    {
        Assert.True(HotbarSlot.Empty.IsEmpty);
        Assert.True(default(HotbarSlot).IsEmpty);
        Assert.Equal(SlotType.Inventory, HotbarSlot.Empty.Type);
        Assert.True(default(HotbarSlot).Item.IsEmpty);
    }

    /// <summary>Out-of-range hotbar bindings are rejected.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(10)]
    public void Hotbar_bindings_are_bounded(int index)
    {
        var hotbar = HotbarState.Empty;

        Assert.Throws<ArgumentOutOfRangeException>(() => hotbar.Get(index));
        Assert.Throws<ArgumentOutOfRangeException>(() => hotbar.With(index, HotbarSlot.Empty));
    }

    /// <summary>Two hotbars with the same bindings are the same value.</summary>
    [Fact]
    public void Hotbar_equality_is_by_value()
    {
        var binding = new HotbarSlot(Sword, SlotType.Equipment);
        var first = HotbarState.Empty.With(4, binding);
        var second = HotbarState.Empty.With(4, binding);

        Assert.Equal(first, second);
    }
}
