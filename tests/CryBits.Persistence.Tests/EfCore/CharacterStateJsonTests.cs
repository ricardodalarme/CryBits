using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Records;
using CryBits.Persistence.Tests.Models;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>The stored form of a character: the goods and sections columns, and the whole state.</summary>
public sealed class CharacterStateJsonTests
{
    [Fact]
    public void RoundTrip_PreservesEveryField()
    {
        var state = ProviderTestData.RichState();

        var decoded = CharacterStateJson.TryDeserialize(CharacterStateJson.Serialize(state));

        Assert.True(decoded.IsSuccess, Failure(decoded));
        Assert.True(state.ContentEquals(decoded.Value));
    }

    [Fact]
    public void Enums_are_stored_by_name()
    {
        var json = CharacterStateJson.Serialize(ProviderTestData.RichState());

        Assert.Contains("\"facing\":\"Down\"", json, StringComparison.Ordinal);
        Assert.Contains("\"slot\":\"Weapon\"", json, StringComparison.Ordinal);
        Assert.Contains("\"slot\":\"Accessory\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"facing\":3", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"facing\":\"Down\"", "\"facing\":\"Sideways\"")]
    [InlineData("\"slot\":7", "\"slot\":0")]
    [InlineData("\"goods\"", "\"gods\"")]
    [InlineData("\"sections\"", "\"section\"")]
    [InlineData("\"level\":5", "\"level\":0")]
    public void Deserialize_RejectsADocumentItCannotTrust(string stored, string broken)
    {
        var json = CharacterStateJson
            .Serialize(ProviderTestData.RichState())
            .Replace(stored, broken, StringComparison.Ordinal);

        var result = CharacterStateJson.TryDeserialize(json);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData(" ")]
    public void Deserialize_RejectsTextThatIsNoDocument(string json)
    {
        Assert.Equal(PersistenceErrors.InvalidState, CharacterStateJson.TryDeserialize(json).Error.Code);
    }

    [Fact]
    public async Task StoredColumns_HoldGoodsAndSectionsAsJsonText()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(TestData.Character(state: ProviderTestData.RichState()));

        await using var context = database.CreateContext();
        var row = await context.Characters.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);

        Assert.Contains("\"bag\"", row.GoodsJson, StringComparison.Ordinal);
        Assert.Contains("\"worn\"", row.GoodsJson, StringComparison.Ordinal);
        Assert.Contains("\"owed\"", row.GoodsJson, StringComparison.Ordinal);
        Assert.Contains("\"mygame.removed\"", row.SectionsJson, StringComparison.Ordinal);
        Assert.Equal(5, row.Level);
    }

    private static string? Failure<T>(Core.Results.Result<T> result) => result.IsFailure ? result.Error.Message : null;
}
