using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Persistence.Models;
using System.Text.Json;
using System.Text.Json.Serialization;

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
        Assert.Empty(state.Quests);
    }

    /// <summary>The schema version is durable data, so a migration can distinguish v1, v2, v3 and v4.</summary>
    [Fact]
    public void Schema_version_is_preserved_and_bounded()
    {
        Assert.Equal(4, CharacterState.CurrentSchemaVersion);

        var current = TestData.State();
        Assert.Equal(4, current.SchemaVersion);
        Assert.True(current.IsCurrentSchemaVersion);

        var legacy = TestData.State(schemaVersion: 1);
        Assert.Equal(1, legacy.SchemaVersion);
        Assert.False(legacy.IsCurrentSchemaVersion);

        var legacyV2 = TestData.State(schemaVersion: 2);
        Assert.Equal(2, legacyV2.SchemaVersion);
        Assert.False(legacyV2.IsCurrentSchemaVersion);

        var legacyV3 = TestData.State(schemaVersion: 3);
        Assert.Equal(3, legacyV3.SchemaVersion);
        Assert.False(legacyV3.IsCurrentSchemaVersion);

        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.State(schemaVersion: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.State(schemaVersion: 5));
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
            Quests = default,
        };

        Assert.False(state.Inventory.IsDefault);
        Assert.Empty(state.Inventory);
        Assert.False(state.Equipment.IsDefault);
        Assert.Empty(state.Equipment);
        Assert.False(state.Hotbar.IsDefault);
        Assert.Empty(state.Hotbar);
        Assert.False(state.Quests.IsDefault);
        Assert.Empty(state.Quests);
    }

    /// <summary>Module sections are unique, versioned, and normalized to name order.</summary>
    [Fact]
    public void Module_sections_are_validated_and_sorted()
    {
        var state = TestData.State(sections:
        [
            new ModuleSaveSection("mygame.zeta", 2, "{}"),
            new ModuleSaveSection("mygame.alpha", 1, "{\"level\":1}"),
        ]);

        Assert.Equal(2, state.Sections.Length);
        Assert.Equal("mygame.alpha", state.Sections[0].Name);
        Assert.Equal("mygame.zeta", state.Sections[1].Name);
        Assert.Equal(2, state.Sections[1].Version);

        Assert.Throws<ArgumentException>(() => TestData.State(sections:
        [
            new ModuleSaveSection("mygame.alpha", 1, "{}"),
            new ModuleSaveSection("mygame.alpha", 1, "{}"),
        ]));
        Assert.Throws<ArgumentException>(() => new ModuleSaveSection(" ", 1, "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModuleSaveSection("mygame.alpha", 0, "{}"));
        Assert.Throws<ArgumentNullException>(() => new ModuleSaveSection("mygame.alpha", 1, null!));
    }

    /// <summary>Quest slots are bounded, non-negative, unique, and drop empty identities.</summary>
    [Fact]
    public void Quest_slots_are_validated()
    {
        var quest = new ContentId<QuestDefinition>(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));
        var entry = new QuestSlotState(0, quest, 2, 1, 0, 0, Done: true);
        Assert.True(entry.IsValid);
        Assert.Equal(2, entry.Kills(0));
        Assert.Equal(1, entry.Kills(1));
        Assert.False(new QuestSlotState(QuestSlotState.Capacity, quest, 0, 0, 0, 0, false).IsValid);
        Assert.False(new QuestSlotState(0, quest, -1, 0, 0, 0, false).IsValid);

        var withQuests = TestData.State(quests: [entry]);
        Assert.Single(withQuests.Quests);
        Assert.Equal(entry, withQuests.Quests[0]);

        var hole = TestData.State(quests: [new QuestSlotState(0, ContentId<QuestDefinition>.Empty, 0, 0, 0, 0, false)]);
        Assert.Empty(hole.Quests);

        Assert.Throws<ArgumentException>(() =>
            TestData.State(quests: [new QuestSlotState(QuestSlotState.Capacity, quest, 0, 0, 0, 0, false)]));
        Assert.Throws<ArgumentException>(() =>
            TestData.State(quests: [new QuestSlotState(0, quest, -1, 0, 0, 0, false)]));
        Assert.Throws<ArgumentException>(() =>
            TestData.State(quests: [entry, entry]));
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
        Assert.False(state.Quests.IsDefault);
        Assert.Equal(InventorySlotState.Capacity, 30);
        Assert.Equal(HotbarSlotState.Capacity, 10);
        Assert.Equal(128, QuestSlotState.Capacity);
    }

    /// <summary>Zone, map, level, progression counters, and vitals are bounded durable data.</summary>
    [Fact]
    public void Location_progression_and_vitals_are_validated()
    {
        var state = TestData.State();

        Assert.Throws<ArgumentException>(() => state with { Zone = ZoneId.Empty });
        Assert.Throws<ArgumentException>(() => state with { Map = MapId.Empty });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { Level = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { Experience = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { StatPoints = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { PlayedTicks = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { Vitals = new Vitals(101, 40, 100, 50) });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { Vitals = new Vitals(80, 51, 100, 50) });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { Vitals = new Vitals(-1, 40, 100, 50) });
        Assert.Throws<ArgumentOutOfRangeException>(() => state with { Vitals = new Vitals(80, 40, -1, 50) });
        Assert.Throws<ArgumentException>(() => state with { PartyId = Guid.Empty });
    }

    /// <summary>Record equality is reference-based for the arrays; ContentEquals is structural.</summary>
    [Fact]
    public void Content_equality_is_structural_for_slot_arrays()
    {
        var first = TestData.State();
        var second = TestData.State();

        Assert.NotEqual(first, second);
        Assert.True(first.ContentEquals(second));

        var changed = second with
        {
            Inventory = [new InventorySlotState(0, TestData.ItemId, 6)],
        };

        Assert.False(first.ContentEquals(changed));
        Assert.False(first.ContentEquals(null));

        var quest = new ContentId<QuestDefinition>(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));
        var withQuest = second with { Quests = [new QuestSlotState(0, quest, 0, 0, 0, 0, Done: false)] };
        Assert.False(first.ContentEquals(withQuest));
        Assert.True(withQuest.ContentEquals(withQuest with { }));
    }

    /// <summary>The document round-trips through System.Text.Json with the pinned enum and slot shape.</summary>
    [Fact]
    public void Json_round_trip_preserves_slots_enums_and_schema_version()
    {
        var state = TestData.State() with
        {
            Inventory =
            [
                new InventorySlotState(0, TestData.ItemId, 5),
                new InventorySlotState(4, ContentId<ItemDefinition>.Empty, 0),
            ],
            Equipment = [new EquipmentSlotState(EquipmentSlot.Armor, TestData.ItemId)],
            Hotbar = [new HotbarSlotState(2, TestData.ItemId)],
            Quests =
            [
                new QuestSlotState(
                    1,
                    new ContentId<QuestDefinition>(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd")),
                    2,
                    1,
                    0,
                    0,
                    Done: true),
            ],
        };
        var options = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter() },
        };

        var json = JsonSerializer.Serialize(state, options);
        var restored = JsonSerializer.Deserialize<CharacterState>(json, options);

        Assert.NotNull(restored);
        Assert.True(state.ContentEquals(restored));
        Assert.Equal(CharacterState.CurrentSchemaVersion, restored.SchemaVersion);
        Assert.Equal(2, restored.Inventory.Length);
        Assert.Equal(4, restored.Inventory[1].Slot);
        Assert.Equal(EquipmentSlot.Armor, restored.Equipment[0].Slot);
        Assert.Equal(2, restored.Hotbar[0].Slot);
        Assert.Equal(2, restored.Quests[0].Kills0);
        Assert.True(restored.Quests[0].Done);
        Assert.Contains("\"Facing\":\"Down\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Slot\":\"Armor\"", json, StringComparison.Ordinal);
        Assert.Contains("\"SchemaVersion\":4", json, StringComparison.Ordinal);
    }
}
