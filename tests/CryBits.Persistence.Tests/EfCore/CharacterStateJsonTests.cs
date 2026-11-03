using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Models;
using Microsoft.EntityFrameworkCore;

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
    public void SerializedDocument_PinsV1SchemaVersionAndEnumNames()
    {
        var json = CharacterStateJson.Serialize(ProviderTestData.RichState());

        Assert.Contains("\"schemaVersion\":1", json, StringComparison.Ordinal);
        Assert.Contains("\"facing\":\"Down\"", json, StringComparison.Ordinal);
        Assert.Contains("\"slot\":\"Weapon\"", json, StringComparison.Ordinal);
        Assert.Contains("\"slot\":\"Accessory\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"facing\":3", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_RejectsANewerSchemaVersion()
    {
        var json = CharacterStateJson.Serialize(ProviderTestData.RichState())
            .Replace("\"schemaVersion\":1", "\"schemaVersion\":2", StringComparison.Ordinal);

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

        Assert.Contains("\"schemaVersion\":1", stored, StringComparison.Ordinal);
        Assert.Contains("\"inventory\"", stored, StringComparison.Ordinal);
        Assert.Contains("\"equipment\"", stored, StringComparison.Ordinal);
        Assert.Contains("\"hotbar\"", stored, StringComparison.Ordinal);
        Assert.Contains("\"lastSeenAt\"", stored, StringComparison.Ordinal);
    }

    private static string? Failure<T>(CryBits.Core.Results.Result<T> result) =>
        result.IsFailure ? result.Error.Message : null;
}
