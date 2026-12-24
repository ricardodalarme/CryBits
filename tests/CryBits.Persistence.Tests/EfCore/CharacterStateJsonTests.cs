using CryBits.Core.Ids;
using CryBits.Content.Definitions;
using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Nodes;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// The versioned character state document format.
/// </summary>
public sealed class CharacterStateJsonTests
{
    [Fact]
    public void RoundTrip_PreservesEveryFieldIncludingSlots()
    {
        var state = ProviderTestData.RichState(partyId: TestData.PartyId);

        var json = CharacterStateJson.Serialize(state);
        var decoded = CharacterStateJson.TryDeserialize(json);

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.True(state.ContentEquals(decoded.Value));
        Assert.Equal(CharacterState.CurrentSchemaVersion, decoded.Value.SchemaVersion);
    }

    [Fact]
    public void RoundTrip_KeepsSpellsAndASpellOnTheHotbar()
    {
        var spell = Guid.Parse("e2201000-0000-4000-8000-000000000001");
        var state = ProviderTestData.RichState() with
        {
            Hotbar = [new HotbarSlotState(3, new ContentId<ItemDefinition>(spell), IsSpell: true)],
            Spells = [new SpellState(spell, 45)],
        };

        var decoded = CharacterStateJson.TryDeserialize(CharacterStateJson.Serialize(state));

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.True(Assert.Single(decoded.Value.Hotbar).IsSpell);
        Assert.Equal(new SpellState(spell, 45), Assert.Single(decoded.Value.Spells));
    }

    [Fact]
    public void SerializedDocument_PinsCurrentSchemaVersionAndEnumNames()
    {
        var json = CharacterStateJson.Serialize(ProviderTestData.RichState());

        Assert.Contains("\"schemaVersion\":5", json, StringComparison.Ordinal);
        Assert.Contains("\"facing\":\"Down\"", json, StringComparison.Ordinal);
        Assert.Contains("\"slot\":\"Weapon\"", json, StringComparison.Ordinal);
        Assert.Contains("\"slot\":\"Accessory\"", json, StringComparison.Ordinal);
        Assert.Contains("\"quests\":", json, StringComparison.Ordinal);
        Assert.Contains("\"kills0\":2", json, StringComparison.Ordinal);
        Assert.Contains("\"lookId\":\"bbbbbbbb-0000-0000-0000-000000000001\"", json, StringComparison.Ordinal);
        Assert.Contains("\"sections\":", json, StringComparison.Ordinal);
        Assert.Contains("\"customVitals\":", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"facing\":3", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Serialize_RefusesToDropALookFromALegacyDocument(int schemaVersion)
    {
        var state = TestData.State(schemaVersion: schemaVersion) with { Quests = [], LookId = Guid.CreateVersion7() };

        Assert.Throws<InvalidOperationException>(() => CharacterStateJson.Serialize(state));
    }

    [Fact]
    public void Deserialize_MigratesALegacyVersion2DocumentWithNoLook()
    {
        var legacy = TestData.State(schemaVersion: 2, partyId: TestData.PartyId);
        var json = CharacterStateJson.Serialize(legacy);

        Assert.Contains("\"schemaVersion\":2", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"lookId\"", json, StringComparison.Ordinal);

        var decoded = CharacterStateJson.TryDeserialize(json);

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.Equal(CharacterState.CurrentSchemaVersion, decoded.Value.SchemaVersion);
        Assert.Null(decoded.Value.LookId);
        Assert.True((legacy with { SchemaVersion = CharacterState.CurrentSchemaVersion }).ContentEquals(decoded.Value));
    }

    [Fact]
    public void Deserialize_MigratesALegacyVersion1DocumentWithAnEmptyQuestLog()
    {
        var legacy = TestData.State(schemaVersion: 1, partyId: TestData.PartyId);
        var json = CharacterStateJson.Serialize(legacy);

        Assert.Contains("\"schemaVersion\":1", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"quests\"", json, StringComparison.Ordinal);

        var decoded = CharacterStateJson.TryDeserialize(json);

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.Equal(CharacterState.CurrentSchemaVersion, decoded.Value.SchemaVersion);
        Assert.Empty(decoded.Value.Quests);
        Assert.True((legacy with { SchemaVersion = CharacterState.CurrentSchemaVersion }).ContentEquals(decoded.Value));
    }

    [Fact]
    public void Deserialize_PreservesUnknownQuestIdentitiesFromAVersion2Document()
    {
        var unknown = new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.QuestDefinition>(
            Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"));
        var state = ProviderTestData.RichState() with
        {
            Quests =
            [
                new QuestSlotState(31, unknown, 3, 2, 1, 0, Done: true),
            ],
        };

        var decoded = CharacterStateJson.TryDeserialize(CharacterStateJson.Serialize(state));

        Assert.True(decoded.IsSuccess, Failure(decoded));
        var entry = Assert.Single(decoded.Value.Quests);
        Assert.Equal(31, entry.Slot);
        Assert.Equal(unknown, entry.Quest);
        Assert.Equal(3, entry.Kills(0));
        Assert.Equal(2, entry.Kills(1));
        Assert.Equal(1, entry.Kills(2));
        Assert.Equal(0, entry.Kills(3));
        Assert.True(entry.Done);
    }

    [Fact]
    public void Deserialize_MigratesALegacyVersion3DocumentWithNoModuleSections()
    {
        var legacy = TestData.State(schemaVersion: 3, partyId: TestData.PartyId, lookId: TestData.PartyId);
        var json = CharacterStateJson.Serialize(legacy);

        Assert.Contains("\"schemaVersion\":3", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"sections\"", json, StringComparison.Ordinal);

        var decoded = CharacterStateJson.TryDeserialize(json);

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.Equal(CharacterState.CurrentSchemaVersion, decoded.Value.SchemaVersion);
        Assert.Equal(TestData.PartyId, decoded.Value.LookId);
        Assert.Empty(decoded.Value.Sections);
        Assert.True((legacy with { SchemaVersion = CharacterState.CurrentSchemaVersion }).ContentEquals(decoded.Value));
    }

    [Fact]
    public void Deserialize_MigratesALegacyVersion4DocumentWithNoCustomVitals()
    {
        var legacy = TestData.State(schemaVersion: 4, partyId: TestData.PartyId);
        var json = CharacterStateJson.Serialize(legacy);

        Assert.Contains("\"schemaVersion\":4", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"customVitals\"", json, StringComparison.Ordinal);

        var decoded = CharacterStateJson.TryDeserialize(json);

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.Equal(CharacterState.CurrentSchemaVersion, decoded.Value.SchemaVersion);
        Assert.Empty(decoded.Value.CustomVitals);
        Assert.True((legacy with { SchemaVersion = CharacterState.CurrentSchemaVersion }).ContentEquals(decoded.Value));
    }

    [Fact]
    public void RoundTrip_PreservesContentDefinedVitalPools()
    {
        var state = TestData.State() with
        {
            CustomVitals =
            [
                new CustomVitalState("stamina", 40),
                new CustomVitalState("hunger", 65),
            ],
        };

        var decoded = CharacterStateJson.TryDeserialize(CharacterStateJson.Serialize(state));

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.Equal(2, decoded.Value.CustomVitals.Length);
        Assert.Equal("hunger", decoded.Value.CustomVitals[0].Key);
        Assert.Equal(65, decoded.Value.CustomVitals[0].Value);
        Assert.Equal(40, decoded.Value.CustomVitals[1].Value);
    }

    [Fact]
    public void Serialize_RefusesToDropModuleSectionsFromALegacyDocument()
    {
        var state = TestData.State(schemaVersion: 3) with
        {
            Sections = [new ModuleSaveSection("mygame.mining", 1, "{\"level\":3}")],
        };

        Assert.Throws<InvalidOperationException>(() => CharacterStateJson.Serialize(state));
    }

    [Fact]
    public void RoundTrip_PreservesKnownAndUnknownModuleSections()
    {
        var state = TestData.State() with
        {
            Sections =
            [
                new ModuleSaveSection("mygame.mining", 1, "{\"level\":3,\"experience\":25}"),
                new ModuleSaveSection("mygame.removed", 2, "{\"kept\":true}"),
            ],
        };

        var json = CharacterStateJson.Serialize(state);
        var decoded = CharacterStateJson.TryDeserialize(json);

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.True(state.ContentEquals(decoded.Value));
        Assert.Equal(2, decoded.Value.Sections.Length);
        Assert.Equal("mygame.mining", decoded.Value.Sections[0].Name);
        Assert.Equal("{\"level\":3,\"experience\":25}", decoded.Value.Sections[0].Data);
        Assert.Equal("mygame.removed", decoded.Value.Sections[1].Name);
        Assert.Equal(2, decoded.Value.Sections[1].Version);
    }

    [Fact]
    public void RoundTrip_PreservesContentStatsAndCustomEquipment()
    {
        var ringSlot = new CustomEquipmentSlotState(
            "ring",
            1,
            new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition>(Guid.Parse("dddddddd-0000-0000-0000-000000000001")));
        var state = TestData.State() with
        {
            Stats = [new StatValueState("stamina", 12), new StatValueState("luck", 4)],
            CustomEquipment = [ringSlot],
        };

        var decoded = CharacterStateJson.TryDeserialize(CharacterStateJson.Serialize(state));

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.True(state.ContentEquals(decoded.Value));
        Assert.Equal(2, decoded.Value.Stats.Length);
        Assert.Equal("luck", decoded.Value.Stats[0].Key);
        Assert.Equal(4, decoded.Value.Stats[0].Value);
        var savedSlot = Assert.Single(decoded.Value.CustomEquipment);
        Assert.Equal("ring", savedSlot.SlotKey);
        Assert.Equal(1, savedSlot.Copy);
        Assert.Equal(ringSlot.Item, savedSlot.Item);
    }

    [Fact]
    public void Deserialize_RejectsAVersion4DocumentWithoutSections()
    {
        var root = JsonNode.Parse(CharacterStateJson.Serialize(ProviderTestData.RichState()))!.AsObject();
        Assert.True(root.Remove("sections"));

        var result = CharacterStateJson.TryDeserialize(root.ToJsonString());

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
        Assert.Contains("sections", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_RejectsAVersion2DocumentWithoutQuests()
    {
        var root = JsonNode.Parse(CharacterStateJson.Serialize(ProviderTestData.RichState()))!.AsObject();
        Assert.True(root.Remove("quests"));

        var result = CharacterStateJson.TryDeserialize(root.ToJsonString());

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
        Assert.Contains("quests", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_RejectsANewerSchemaVersion()
    {
        var json = CharacterStateJson.Serialize(ProviderTestData.RichState())
            .Replace("\"schemaVersion\":5", "\"schemaVersion\":6", StringComparison.Ordinal);

        var result = CharacterStateJson.TryDeserialize(json);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
        Assert.Contains("schema version", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_RejectsMalformedJson()
    {
        var result = CharacterStateJson.TryDeserialize("{ not json");

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public void Deserialize_RejectsAnEmptyDocument()
    {
        Assert.Equal(
            PersistenceErrors.InvalidState,
            CharacterStateJson.TryDeserialize(" ").Error.Code);
    }

    [Fact]
    public void Deserialize_RejectsAnUnknownEnumName()
    {
        var json = CharacterStateJson.Serialize(ProviderTestData.RichState())
            .Replace("\"facing\":\"Down\"", "\"facing\":\"Sideways\"", StringComparison.Ordinal);

        var result = CharacterStateJson.TryDeserialize(json);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public void Deserialize_RejectsADuplicateSlot()
    {
        var state = TestData.State(
            inventory:
            [
                new InventorySlotState(3, TestData.ItemId, 1),
                new InventorySlotState(4, TestData.ItemId, 2),
            ]);
        var json = CharacterStateJson.Serialize(state)
            .Replace("\"slot\":4", "\"slot\":3", StringComparison.Ordinal);

        var result = CharacterStateJson.TryDeserialize(json);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public void Deserialize_RejectsAMissingAllocatedStatsObject()
    {
        var json = CharacterStateJson.Serialize(ProviderTestData.RichState());
        var key = json.IndexOf("\"allocatedStats\":", StringComparison.Ordinal);
        Assert.True(key >= 0, "The serialized document should contain allocatedStats.");
        var open = json.IndexOf('{', key);
        var close = json.IndexOf('}', open);
        var without = json.Remove(key, close - key + 1)
            .Replace(",,", ",", StringComparison.Ordinal);

        var result = CharacterStateJson.TryDeserialize(without);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
        Assert.Contains("allocatedStats", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_RejectsAMissingVitalsObject()
    {
        var json = CharacterStateJson.Serialize(ProviderTestData.RichState());
        var key = json.IndexOf("\"vitals\":", StringComparison.Ordinal);
        Assert.True(key >= 0, "The serialized document should contain vitals.");
        var open = json.IndexOf('{', key);
        var close = json.IndexOf('}', open);
        var without = json.Remove(key, close - key + 1)
            .Replace(",,", ",", StringComparison.Ordinal);

        var result = CharacterStateJson.TryDeserialize(without);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
        Assert.Contains("vitals", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoredColumn_ContainsJsonTextWithPinnedNames()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(TestData.Character(state: ProviderTestData.RichState()));

        await using var context = database.CreateContext();
        var stored = await context.Database
            .SqlQueryRaw<string>("SELECT \"StateJson\" AS \"Value\" FROM \"characters\"")
            .SingleAsync();

        Assert.Contains("\"schemaVersion\":5", stored, StringComparison.Ordinal);
        Assert.Contains("\"inventory\"", stored, StringComparison.Ordinal);
        Assert.Contains("\"equipment\"", stored, StringComparison.Ordinal);
        Assert.Contains("\"hotbar\"", stored, StringComparison.Ordinal);
        Assert.Contains("\"quests\"", stored, StringComparison.Ordinal);
        Assert.Contains("\"lastSeenAt\"", stored, StringComparison.Ordinal);
    }

    private static string? Failure<T>(CryBits.Core.Results.Result<T> result) =>
        result.IsFailure ? result.Error.Message : null;
}
