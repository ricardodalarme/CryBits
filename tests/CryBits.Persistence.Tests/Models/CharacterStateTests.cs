using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.Tests.Models;

/// <summary>Verifies the durable character document shape, slots, and schema versioning.</summary>
public sealed class CharacterStateTests
{
    /// <summary>Construction preserves the document and marks it current.</summary>
    [Fact]
    public void Construction_preserves_fields()
    {
        var state = TestData.State();

        Assert.Equal(CharacterState.CurrentSchemaVersion, state.SchemaVersion);
        Assert.True(state.IsCurrentSchemaVersion);
        Assert.Equal(TestData.Zone, state.Zone);
        Assert.Equal(TestData.Map, state.Map);
        Assert.Equal(new CryBits.Core.Math.TilePosition(10, 20), state.Tile);
        Assert.Equal(new CryBits.Core.Math.WorldPosition(320, 640), state.World);
        Assert.Equal(CryBits.Core.Math.Direction.Down, state.Facing);
        Assert.Equal(TestData.ClassId, state.ClassId);
        Assert.Equal("Aria", state.DisplayName);
        Assert.Equal(5, state.Level);
        Assert.Equal(1234, state.Experience);
        Assert.Equal(3, state.StatPoints);
        Assert.Equal(new StatBlock(1, 2, 3, 4, 5), state.AllocatedStats);
        Assert.Equal(new Vitals(80, 40, 100, 50), state.Vitals);
        Assert.Equal(900, state.PlayedTicks);
        Assert.Null(state.PartyId);
        Assert.Single(state.Inventory);
        Assert.Single(state.Equipment);
        Assert.Single(state.Hotbar);
    }

    /// <summary>The schema version is durable data, so a future migration can distinguish v1.</summary>
    [Fact]
    public void Schema_version_is_preserved_and_bounded()
    {
        Assert.Equal(1, CharacterState.CurrentSchemaVersion);

        var current = TestData.State();
        Assert.Equal(1, current.SchemaVersion);
        Assert.True(current.IsCurrentSchemaVersion);

        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.State(schemaVersion: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.State(schemaVersion: 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => current with { SchemaVersion = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => current with { SchemaVersion = CharacterState.CurrentSchemaVersion + 1 });
    }

    /// <summary>Default slot arrays normalize to empty instead of a default immutable array.</summary>
    [Fact]
    public void Default_slot_arrays_normalize_to_empty()
    {
        var state = TestData.State(
            inventory: [],
            equipment: [],
            hotbar: []) with
        {
            Inventory = default,
            Equipment = default,
            Hotbar = default,
        };

        Assert.False(state.Inventory.IsDefault);
        Assert.Empty(state.Inventory);
        Assert.False(state.Equipment.IsDefault);
        Assert.Empty(state.Equipment);
        Assert.False(state.Hotbar.IsDefault);
        Assert.Empty(state.Hotbar);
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
            TestData.State(inventory: [new InventorySlotState(InventorySlotState.Capacity, TestData.ItemId, 1)]));
        Assert.Throws<ArgumentException>(() =>
            TestData.State(inventory:
            [
                new InventorySlotState(0, TestData.ItemId, 1),
                new InventorySlotState(0, TestData.ItemId, 2),
            ]));
    }

    /// <summary>Equipment slots must be defined and unique, and hotbar keys must be inside the bar.</summary>
    [Fact]
    public void Equipment_and_hotbar_slots_are_validated()
    {
        Assert.True(new EquipmentSlotState(EquipmentSlot.Weapon, TestData.ItemId).IsValid);
        Assert.True(new EquipmentSlotState(EquipmentSlot.Accessory, ContentId<ItemDefinition>.Empty).IsEmpty);
        Assert.False(new EquipmentSlotState((EquipmentSlot)EquipmentSlotState.Capacity, TestData.ItemId).IsValid);

        Assert.Throws<ArgumentException>(() =>
            TestData.State(equipment:
            [
                new EquipmentSlotState(EquipmentSlot.Weapon, TestData.ItemId),
                new EquipmentSlotState(EquipmentSlot.Weapon, TestData.ItemId),
            ]));
        Assert.Throws<ArgumentException>(() =>
            TestData.State(equipment: [new EquipmentSlotState((EquipmentSlot)99, TestData.ItemId)]));

        Assert.True(new HotbarSlotState(0, TestData.ItemId).IsValid);
        Assert.False(new HotbarSlotState(HotbarSlotState.Capacity, TestData.ItemId).IsValid);
        Assert.Throws<ArgumentException>(() =>
            TestData.State(hotbar: [new HotbarSlotState(-1, TestData.ItemId)]));
        Assert.Throws<ArgumentException>(() =>
            TestData.State(hotbar:
            [
                new HotbarSlotState(2, TestData.ItemId),
                new HotbarSlotState(2, TestData.ItemId),
            ]));
    }

    /// <summary>An absent party is null; an empty party identity is rejected.</summary>
    [Fact]
    public void Party_reference_is_optional_but_never_empty()
    {
        Assert.Null(TestData.State().PartyId);

        var partyId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var withParty = TestData.State(partyId: partyId);
        Assert.Equal(partyId, withParty.PartyId);

        Assert.Throws<ArgumentException>(() => TestData.State(partyId: Guid.Empty));
        Assert.Throws<ArgumentException>(() => withParty with { PartyId = Guid.Empty });
    }

    /// <summary>The class and display name are required document data.</summary>
    [Fact]
    public void Class_and_display_name_are_required()
    {
        Assert.Throws<ArgumentException>(() => TestData.State() with { ClassId = ContentId<ClassDefinition>.Empty });
        Assert.Throws<ArgumentException>(() => TestData.State(displayName: " "));
        Assert.Throws<ArgumentException>(() =>
            TestData.State(displayName: new string('a', CharacterState.MaxDisplayNameLength + 1)));
        Assert.Throws<ArgumentException>(() => TestData.State() with { DisplayName = "" });
    }

    /// <summary>Assigned slot collections are immutable arrays that never expose a mutable surface.</summary>
    [Fact]
    public void Slot_collections_are_immutable_arrays()
    {
        var state = TestData.State();

        Assert.False(state.Inventory.IsDefault);
        Assert.False(state.Equipment.IsDefault);
        Assert.False(state.Hotbar.IsDefault);
        Assert.Equal(InventorySlotState.Capacity, 30);
        Assert.Equal(HotbarSlotState.Capacity, 10);
    }
}
