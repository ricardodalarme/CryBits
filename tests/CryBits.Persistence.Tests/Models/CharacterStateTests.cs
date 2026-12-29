using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Persistence.Records;

namespace CryBits.Persistence.Tests.Models;

/// <summary>Verifies the durable character document shape, slots, and schema versioning.</summary>
public sealed class CharacterStateTests
{
    /// <summary>Default slot arrays normalize to empty instead of a default immutable array.</summary>
    [Fact]
    public void Default_slot_arrays_normalize_to_empty()
    {
        var state = TestData.State(inventory: [], equipment: []) with
        {
            Inventory = default,
            Equipment = default,
            Sections = default,
            CustomEquipment = default,
            Owed = default,
        };

        Assert.False(state.Inventory.IsDefault);
        Assert.False(state.Equipment.IsDefault);
        Assert.False(state.Sections.IsDefault);
        Assert.False(state.CustomEquipment.IsDefault);
        Assert.False(state.Owed.IsDefault);
    }

    /// <summary>Module sections are unique, versioned, and normalized to name order.</summary>
    [Fact]
    public void Module_sections_are_validated_and_sorted()
    {
        var state = TestData.State(
            sections:
            [
                new StoredModuleSection("mygame.zeta", 2, "{}"),
                new StoredModuleSection(
                    "mygame.alpha",
                    1, /*lang=json,strict*/
                    "{\"level\":1}"
                ),
            ]
        );

        Assert.Equal(2, state.Sections.Length);
        Assert.Equal("mygame.alpha", state.Sections[0].Name);
        Assert.Equal("mygame.zeta", state.Sections[1].Name);
        Assert.Equal(2, state.Sections[1].Version);

        Assert.Throws<ArgumentException>(() =>
            TestData.State(
                sections:
                [
                    new StoredModuleSection("mygame.alpha", 1, "{}"),
                    new StoredModuleSection("mygame.alpha", 1, "{}"),
                ]
            )
        );
        Assert.Throws<ArgumentException>(() => new StoredModuleSection(" ", 1, "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StoredModuleSection("mygame.alpha", 0, "{}"));
        Assert.Throws<ArgumentNullException>(() => new StoredModuleSection("mygame.alpha", 1, null!));
    }

    /// <summary>Inventory slots must be inside the capacity, consistent, and unique.</summary>
    [Fact]
    public void Inventory_slots_are_validated()
    {
        Assert.True(new InventorySlotState(0, TestData.ItemId, 5).IsValid);
        Assert.True(new InventorySlotState(0, ContentId<ItemDefinition>.Empty, 0).IsEmpty);
        Assert.False(new InventorySlotState(InventorySlotState.Capacity, TestData.ItemId, 1).IsValid);
        Assert.False(new InventorySlotState(-1, TestData.ItemId, 1).IsValid);
        Assert.False(new InventorySlotState(0, TestData.ItemId, 0).IsValid);
        Assert.False(new InventorySlotState(0, ContentId<ItemDefinition>.Empty, 1).IsValid);

        Assert.Throws<ArgumentException>(() =>
            TestData.State(inventory: [new InventorySlotState(InventorySlotState.Capacity, TestData.ItemId, 1)])
        );
        Assert.Throws<ArgumentException>(() =>
            TestData.State(
                inventory:
                [
                    new InventorySlotState(0, TestData.ItemId, 1),
                    new InventorySlotState(0, TestData.ItemId, 2),
                ]
            )
        );
    }

    /// <summary>Equipment slots must be defined and unique.</summary>
    [Fact]
    public void Equipment_slots_are_validated()
    {
        Assert.True(new EquipmentSlotState(EquipmentSlot.Weapon, TestData.ItemId).IsValid);
        Assert.True(new EquipmentSlotState(EquipmentSlot.Accessory, ContentId<ItemDefinition>.Empty).IsEmpty);
        Assert.False(new EquipmentSlotState((EquipmentSlot)EquipmentSlotState.Capacity, TestData.ItemId).IsValid);

        Assert.Throws<ArgumentException>(() =>
            TestData.State(
                equipment:
                [
                    new EquipmentSlotState(EquipmentSlot.Weapon, TestData.ItemId),
                    new EquipmentSlotState(EquipmentSlot.Weapon, TestData.ItemId),
                ]
            )
        );
        Assert.Throws<ArgumentException>(() =>
            TestData.State(equipment: [new EquipmentSlotState((EquipmentSlot)99, TestData.ItemId)])
        );
    }

    /// <summary>The class and display name are required document data.</summary>
    [Fact]
    public void Class_and_display_name_are_required()
    {
        Assert.Throws<ArgumentException>(() => TestData.State() with { ClassId = ContentId<ClassDefinition>.Empty });
        Assert.Throws<ArgumentException>(() => TestData.State(displayName: " "));
        Assert.Throws<ArgumentException>(() =>
            TestData.State(displayName: new string('a', CharacterState.MaxDisplayNameLength + 1))
        );
        Assert.Throws<ArgumentException>(() => TestData.State() with { DisplayName = "" });
    }

    /// <summary>Zone, map, level and played time are bounded durable data.</summary>
    [Fact]
    public void Location_level_and_played_time_are_validated()
    {
        var state = TestData.State();

        Assert.Throws<ArgumentException>(() => state with { Zone = ZoneId.Empty });
        Assert.Throws<ArgumentException>(() => state with { Map = MapId.Empty });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { Level = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { PlayedTicks = -1 });
    }

    /// <summary>Record equality is reference-based for the arrays; ContentEquals is structural.</summary>
    [Fact]
    public void Content_equality_is_structural_for_slot_arrays()
    {
        var first = TestData.State();
        var second = TestData.State();

        Assert.NotEqual(first, second);
        Assert.True(first.ContentEquals(second));

        var changed = second with { Inventory = [new InventorySlotState(0, TestData.ItemId, 6)] };

        Assert.False(first.ContentEquals(changed));
        Assert.False(first.ContentEquals(null));

        Assert.False(
            first.ContentEquals(second with { Sections = [new StoredModuleSection("mygame.mining", 1, "{}")] })
        );
        Assert.False(first.ContentEquals(second with { Owed = [new OwedItemState(TestData.ItemId, 1, 1)] }));
    }
}
