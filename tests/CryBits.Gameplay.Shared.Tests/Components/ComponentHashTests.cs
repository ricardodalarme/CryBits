using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Shared.Tests.Components;

/// <summary>
/// Verifies that component hashes are process-stable, position-sensitive, and consistent with equality.
/// </summary>
public sealed class ComponentHashTests
{
    // A fixed identity makes the expected hashes below true golden values rather than per-run values.
    private static readonly Guid FixedGuid = new("00112233-4455-6677-8899-aabbccddeeff");

    private static ContentId<ItemDefinition> FixedItem => new(FixedGuid);

    private static readonly ContentId<ItemDefinition> Sword = ContentId<ItemDefinition>.New();

    private static readonly ContentId<ItemDefinition> Potion = ContentId<ItemDefinition>.New();

    /// <summary>
    /// The item-stack hash is a fixed value, so it is identical in a fresh process instead of depending
    /// on randomized hashing.
    /// </summary>
    [Fact]
    public void Item_stack_hash_is_process_stable()
    {
        var stack = new ItemStack(FixedItem, 7);

        Assert.Equal(-1274542999, stack.GetHashCode());
        Assert.Equal(-386485695, ItemStack.Empty.GetHashCode());

        // Rebuilding the same value in a separate scope produces the same hash.
        Assert.Equal(stack.GetHashCode(), new ItemStack(new ContentId<ItemDefinition>(FixedGuid), 7).GetHashCode());
        Assert.Equal(stack.GetHashCode(), new ItemStack(FixedItem, 7).GetHashCode());
    }

    /// <summary>The empty slot collections hash to fixed values independent of process state.</summary>
    [Fact]
    public void Empty_slot_collection_hashes_are_process_stable()
    {
        Assert.Equal(-1758749553, InventoryState.Empty.GetHashCode());
        Assert.Equal(1327790250, EquipmentState.Empty.GetHashCode());
        Assert.Equal(15365455, HotbarState.Empty.GetHashCode());
    }

    /// <summary>A filled inventory hashes to a fixed value over its slot position and stack.</summary>
    [Fact]
    public void Filled_inventory_hash_is_process_stable()
    {
        var inventory = InventoryState.Empty.WithSlot(0, new ItemStack(FixedItem, 7));

        Assert.Equal(1339130496, inventory.GetHashCode());
        Assert.Equal(
            inventory.GetHashCode(),
            InventoryState.Empty.WithSlot(0, new ItemStack(new ContentId<ItemDefinition>(FixedGuid), 7)).GetHashCode()
        );
    }

    /// <summary>A slot at a different position produces a different hash.</summary>
    [Fact]
    public void Slot_position_changes_the_inventory_hash()
    {
        var first = InventoryState
            .Empty.WithSlot(0, new ItemStack(FixedItem, 1))
            .WithSlot(29, new ItemStack(FixedItem, 2));
        var swapped = InventoryState
            .Empty.WithSlot(0, new ItemStack(FixedItem, 2))
            .WithSlot(29, new ItemStack(FixedItem, 1));

        Assert.NotEqual(first, swapped);
        Assert.NotEqual(first.GetHashCode(), swapped.GetHashCode());
    }

    /// <summary>A stack at a different equipment slot produces a different hash.</summary>
    [Fact]
    public void Slot_position_changes_the_equipment_hash()
    {
        var stack = new ItemStack(Sword, 1);
        var weapon = EquipmentState.Empty.With(EquipmentSlot.Weapon, stack);
        var armor = EquipmentState.Empty.With(EquipmentSlot.Armor, stack);

        Assert.NotEqual(weapon, armor);
        Assert.NotEqual(weapon.GetHashCode(), armor.GetHashCode());
    }

    /// <summary>A binding at a different hotbar index produces a different hash.</summary>
    [Fact]
    public void Slot_position_changes_the_hotbar_hash()
    {
        var binding = new HotbarSlot(Sword, SlotType.Inventory);
        var first = HotbarState.Empty.With(0, binding);
        var ninth = HotbarState.Empty.With(9, binding);

        Assert.NotEqual(first, ninth);
        Assert.NotEqual(first.GetHashCode(), ninth.GetHashCode());
    }

    /// <summary>The hotbar binding hash is a fixed value over its identity and slot kind.</summary>
    [Fact]
    public void Hotbar_hash_is_process_stable()
    {
        var binding = new HotbarSlot(FixedItem, SlotType.Equipment);

        Assert.Equal(-590424993, binding.GetHashCode());

        var hotbar = HotbarState.Empty.With(2, binding);

        Assert.Equal(-269997440, hotbar.GetHashCode());
        Assert.Equal(
            hotbar.GetHashCode(),
            HotbarState.Empty.With(2, new HotbarSlot(FixedItem, SlotType.Equipment)).GetHashCode()
        );
    }

    /// <summary>Equal slot collections always share a hash, regardless of construction order.</summary>
    [Fact]
    public void Equal_values_share_a_hash()
    {
        var first = InventoryState.Empty.WithSlot(0, new ItemStack(Sword, 1)).WithSlot(29, new ItemStack(Potion, 2));
        var second = InventoryState.Empty.WithSlot(29, new ItemStack(Potion, 2)).WithSlot(0, new ItemStack(Sword, 1));

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());

        var equipment = EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(Sword, 1));
        Assert.Equal(
            equipment.GetHashCode(),
            EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(Sword, 1)).GetHashCode()
        );

        var hotbar = HotbarState.Empty.With(0, new HotbarSlot(Sword, SlotType.Inventory));
        Assert.Equal(
            hotbar.GetHashCode(),
            HotbarState.Empty.With(0, new HotbarSlot(Sword, SlotType.Inventory)).GetHashCode()
        );
    }
}
