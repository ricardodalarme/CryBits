using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Shared.Tests.Components;

/// <summary>Verifies the slot views, independent copies, and slot-kind layout.</summary>
public sealed class SlotSnapshotTests
{
    private static readonly ContentId<ItemDefinition> Sword = ContentId<ItemDefinition>.New();
    private static readonly ContentId<ItemDefinition> Potion = ContentId<ItemDefinition>.New();

    /// <summary>The slot view agrees with the indexed getter for every inventory slot.</summary>
    [Fact]
    public void Inventory_slots_agree_with_get_slot()
    {
        var inventory = InventoryState
            .Empty.WithSlot(0, new ItemStack(Sword, 1))
            .WithSlot(15, new ItemStack(Potion, 7))
            .WithSlot(InventoryState.Capacity - 1, new ItemStack(Sword, 3));
        var slots = inventory.Slots;

        Assert.Equal(InventoryState.Capacity, slots.Length);

        for (var index = 0; index < InventoryState.Capacity; index++)
        {
            Assert.Equal(inventory.GetSlot(index), slots[index]);
        }
    }

    /// <summary>The slot view agrees with the indexed getter for every equipment slot.</summary>
    [Fact]
    public void Equipment_slots_agree_with_get()
    {
        var equipment = EquipmentState
            .Empty.With(EquipmentSlot.Weapon, new ItemStack(Sword, 1))
            .With(EquipmentSlot.Accessory, new ItemStack(Potion, 2));
        var slots = equipment.Slots;

        Assert.Equal(EquipmentState.Capacity, slots.Length);

        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            Assert.Equal(equipment.Get(slot), slots[(int)slot]);
        }
    }

    /// <summary>The slot view agrees with the indexed getter for every hotbar binding.</summary>
    [Fact]
    public void Hotbar_slots_agree_with_get()
    {
        var hotbar = HotbarState
            .Empty.With(0, new HotbarSlot(Sword, SlotType.Inventory))
            .With(9, new HotbarSlot(Potion, SlotType.Hotbar));
        var slots = hotbar.Slots;

        Assert.Equal(HotbarState.Capacity, slots.Length);

        for (var index = 0; index < HotbarState.Capacity; index++)
        {
            Assert.Equal(hotbar.Get(index), slots[index]);
        }
    }

    /// <summary>A copied inventory snapshot is independent of the source value.</summary>
    [Fact]
    public void Inventory_copy_is_independent_of_the_source()
    {
        var source = InventoryState.Empty.WithSlot(0, new ItemStack(Sword, 1));
        var snapshot = new ItemStack[InventoryState.Capacity];

        source.CopySlotsTo(snapshot);

        Assert.Equal(new ItemStack(Sword, 1), snapshot[0]);

        snapshot[0] = ItemStack.Empty;

        Assert.Equal(new ItemStack(Sword, 1), source.GetSlot(0));
        Assert.False(source.GetSlot(0).IsEmpty);
    }

    /// <summary>A copied equipment snapshot is independent of the source value.</summary>
    [Fact]
    public void Equipment_copy_is_independent_of_the_source()
    {
        var source = EquipmentState.Empty.With(EquipmentSlot.Helmet, new ItemStack(Sword, 2));
        var snapshot = new ItemStack[EquipmentState.Capacity];

        source.CopySlotsTo(snapshot);
        snapshot[(int)EquipmentSlot.Helmet] = new ItemStack(Potion, 9);

        Assert.Equal(new ItemStack(Sword, 2), source.Get(EquipmentSlot.Helmet));
        Assert.Equal(new ItemStack(Potion, 9), snapshot[(int)EquipmentSlot.Helmet]);
    }

    /// <summary>A copied hotbar snapshot is independent of the source value.</summary>
    [Fact]
    public void Hotbar_copy_is_independent_of_the_source()
    {
        var binding = new HotbarSlot(Sword, SlotType.Equipment);
        var source = HotbarState.Empty.With(3, binding);
        var snapshot = new HotbarSlot[HotbarState.Capacity];

        source.CopySlotsTo(snapshot);
        snapshot[3] = HotbarSlot.Empty;

        Assert.Equal(binding, source.Get(3));
        Assert.True(snapshot[3].IsEmpty);
    }

    /// <summary>Copying into a buffer with spare room leaves the excess entries untouched.</summary>
    [Fact]
    public void Copy_slots_leaves_extra_destination_entries_untouched()
    {
        var source = InventoryState.Empty.WithSlot(0, new ItemStack(Sword, 1));
        var snapshot = new ItemStack[InventoryState.Capacity + 2];
        var untouched = new ItemStack(Potion, 4);
        snapshot[^1] = untouched;
        snapshot[^2] = untouched;

        source.CopySlotsTo(snapshot);

        Assert.Equal(new ItemStack(Sword, 1), snapshot[0]);
        Assert.Equal(untouched, snapshot[^1]);
        Assert.Equal(untouched, snapshot[^2]);
    }

    /// <summary>Copying into a buffer that is too short is rejected.</summary>
    [Fact]
    public void Copy_slots_rejects_a_short_destination()
    {
        Assert.Throws<ArgumentException>(() =>
            InventoryState.Empty.CopySlotsTo(new ItemStack[InventoryState.Capacity - 1])
        );
        Assert.Throws<ArgumentException>(() =>
            EquipmentState.Empty.CopySlotsTo(new ItemStack[EquipmentState.Capacity - 1])
        );
        Assert.Throws<ArgumentException>(() => HotbarState.Empty.CopySlotsTo(new HotbarSlot[HotbarState.Capacity - 1]));
    }

    /// <summary>Copying a default value still fills every destination slot with an empty value.</summary>
    [Fact]
    public void Copy_slots_of_an_empty_value_fills_every_destination_entry()
    {
        var snapshot = new ItemStack[InventoryState.Capacity];
        Array.Fill(snapshot, new ItemStack(Sword, 3));

        InventoryState.Empty.CopySlotsTo(snapshot);

        foreach (var slot in snapshot)
        {
            Assert.True(slot.IsEmpty);
        }
    }

    /// <summary>Only the non-empty slots are counted.</summary>
    [Fact]
    public void Used_slot_count_matches_the_occupied_slots()
    {
        var inventory = InventoryState
            .Empty.WithSlot(0, new ItemStack(Sword, 1))
            .WithSlot(10, new ItemStack(Potion, 2))
            .WithSlot(29, new ItemStack(Sword, 3));
        var equipment = EquipmentState
            .Empty.With(EquipmentSlot.Weapon, new ItemStack(Sword, 1))
            .With(EquipmentSlot.Boots, new ItemStack(Potion, 2));
        var hotbar = HotbarState
            .Empty.With(1, new HotbarSlot(Sword, SlotType.Inventory))
            .With(9, new HotbarSlot(Potion, SlotType.Equipment));

        Assert.Equal(3, inventory.UsedSlotCount);
        Assert.Equal(2, equipment.UsedSlotCount);
        Assert.Equal(2, hotbar.UsedSlotCount);

        Assert.Equal(0, InventoryState.Empty.UsedSlotCount);
        Assert.Equal(0, EquipmentState.Empty.UsedSlotCount);
        Assert.Equal(0, HotbarState.Empty.UsedSlotCount);

        Assert.Equal(1, inventory.ClearSlot(29).ClearSlot(10).UsedSlotCount);
    }

    /// <summary>
    /// <see cref="EquipmentSlot"/> stays contiguous from zero, which is what the inline slot buffer
    /// indexes by.
    /// </summary>
    [Fact]
    public void Equipment_slot_kinds_are_contiguous()
    {
        var slots = Enum.GetValues<EquipmentSlot>();

        Assert.Equal(6, slots.Length);
        Assert.Equal(EquipmentSlotCatalog.BuiltInCapacity, slots.Length);

        for (var index = 0; index < slots.Length; index++)
        {
            Assert.Equal(index, (int)slots[index]);
        }

        Assert.Equal(EquipmentSlot.Weapon, slots[0]);
        Assert.Equal(EquipmentSlot.Accessory, slots[^1]);
    }
}
