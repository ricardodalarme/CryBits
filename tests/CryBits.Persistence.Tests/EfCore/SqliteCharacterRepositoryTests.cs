using CryBits.Persistence.Models;
using Microsoft.EntityFrameworkCore;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// Character persistence against a real SQLite file, including the state document.
/// </summary>
public sealed class SqliteCharacterRepositoryTests
{
    [Fact]
    public async Task Create_Get_RoundTripsTheWholeDocument()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var character = TestData.Character(state: ProviderTestData.RichState());
        await database.SeedAsync(character);

        await using var store = database.CreateStore();
        var result = await store.Characters.GetAsync(character.Id);

        Assert.True(result.IsSuccess, Failure(result));
        var stored = result.Value;
        Assert.Equal(character.NameNormalized, stored.NameNormalized);
        Assert.Equal(character.ClassId, stored.ClassId);
        Assert.Equal(character.ContentRevision, stored.ContentRevision);
        Assert.Equal(character.StateSchemaVersion, stored.StateSchemaVersion);
        Assert.True(character.State.ContentEquals(stored.State));

        var state = stored.State;
        Assert.Equal(3, state.Inventory.Length);
        Assert.Equal(5, state.Inventory[0].Amount);
        Assert.True(state.Inventory[2].IsEmpty);
        Assert.Equal(2, state.Equipment.Length);
        Assert.Equal(2, state.Hotbar.Length);
        Assert.Equal(9, state.Hotbar[1].Slot);
    }

    [Fact]
    public async Task ListByAccount_IsOrderedByNormalizedName()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var account = TestData.Account(usernameNormalized: "list", id: TestData.AccountId);
        await database.SeedAsync(
            TestData.Character(id: TestData.OtherCharacterId, nameNormalized: "zoe", nameDisplay: "Zoe"),
            account);
        await database.SeedAsync(
            TestData.Character(id: TestData.ThirdCharacterId, nameNormalized: "amy", nameDisplay: "Amy"),
            account);

        await using var store = database.CreateStore();
        var result = await store.Characters.ListByAccountAsync(account.Id);

        Assert.True(result.IsSuccess, Failure(result));
        Assert.Equal(["amy", "zoe"], result.Value.Select(character => character.NameNormalized));
    }

    [Fact]
    public async Task Create_MapsAGloballyUniqueNameToDuplicate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var account = TestData.Account();
        await database.SeedAsync(TestData.Character(), account);

        await using var store = database.CreateStore();
        var duplicate = await store.Characters.CreateAsync(
            TestData.Character(
                id: TestData.OtherCharacterId,
                accountId: account.Id,
                nameNormalized: "aria",
                nameDisplay: "Aria"));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);
    }

    [Fact]
    public async Task Update_AdvancesTheVersionAndReplacesTheDocument()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var character = TestData.Character();
        await database.SeedAsync(character);

        await using var store = database.CreateStore();
        var nextState = character.State with { Level = 9, PlayedTicks = 5000 };
        var updated = character.WithState(
            nextState,
            character.ContentRevision,
            TestData.Updated,
            TestData.Updated);

        var result = await store.Characters.UpdateAsync(updated, character.Version);

        Assert.True(result.IsSuccess, Failure(result));
        Assert.Equal(1, result.Value.Version);
        Assert.Equal(9, result.Value.State.Level);
        Assert.Equal(5000, result.Value.State.PlayedTicks);
        Assert.Equal(TestData.Updated, result.Value.LastSeenAt);
        Assert.Equal(TestData.Updated, result.Value.State.LastSeenAt);
    }

    [Fact]
    public async Task TwoWriters_OneWins_OneConflicts_AndNoUpdateIsLost()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var character = TestData.Character();
        await database.SeedAsync(character);

        await using var first = database.CreateStore();
        await using var second = database.CreateStore();

        var firstView = await first.Characters.GetAsync(character.Id);
        var secondView = await second.Characters.GetAsync(character.Id);
        Assert.True(firstView.IsSuccess && secondView.IsSuccess);

        var firstWrite = await first.Characters.UpdateAsync(
            firstView.Value.WithState(
                firstView.Value.State with { Level = 6 },
                firstView.Value.ContentRevision,
                TestData.Updated,
                null),
            firstView.Value.Version);
        Assert.True(firstWrite.IsSuccess, Failure(firstWrite));

        var secondWrite = await second.Characters.UpdateAsync(
            secondView.Value.WithState(
                secondView.Value.State with { Level = 7 },
                secondView.Value.ContentRevision,
                TestData.Updated,
                null),
            secondView.Value.Version);

        Assert.True(secondWrite.IsFailure);
        Assert.Equal(PersistenceErrors.Conflict, secondWrite.Error.Code);

        var stored = await first.Characters.GetAsync(character.Id);
        Assert.Equal(6, stored.Value.State.Level);
        Assert.Equal(1, stored.Value.Version);
    }

    [Fact]
    public async Task Restart_ReadsTheLatestCommittedSnapshot()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var character = TestData.Character();
        await database.SeedAsync(character);

        await using (var first = database.CreateStore())
        {
            var loaded = await first.Characters.GetAsync(character.Id);
            var saved = await first.Characters.UpdateAsync(
                loaded.Value.WithState(
                    loaded.Value.State with { Level = 12, Experience = 9000 },
                    loaded.Value.ContentRevision,
                    TestData.Updated,
                    TestData.Updated),
                loaded.Value.Version);
            Assert.True(saved.IsSuccess, Failure(saved));
        }

        await using var restarted = database.CreateStore();
        var reloaded = await restarted.Characters.GetAsync(character.Id);

        Assert.True(reloaded.IsSuccess, Failure(reloaded));
        Assert.Equal(12, reloaded.Value.State.Level);
        Assert.Equal(9000, reloaded.Value.State.Experience);
        Assert.Equal(1, reloaded.Value.Version);
        Assert.Equal(TestData.Updated, reloaded.Value.LastSeenAt);
    }

    [Fact]
    public async Task Update_RejectsARecordVersionThatDisagreesWithTheExpectedVersion()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var character = TestData.Character();
        await database.SeedAsync(character);

        await using var store = database.CreateStore();
        var result = await store.Characters.UpdateAsync(character, expectedVersion: 4);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task LegacyVersion1Document_LoadsWithAnEmptyQuestLogAndUpgradesOnSave()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var legacyState = TestData.State(schemaVersion: 1);
        var character = TestData.Character(state: legacyState);
        await database.SeedAsync(character);

        await using var store = database.CreateStore();
        var loaded = await store.Characters.GetAsync(character.Id);

        Assert.True(loaded.IsSuccess, Failure(loaded));
        Assert.Equal(CharacterState.CurrentSchemaVersion, loaded.Value.StateSchemaVersion);
        Assert.Equal(CharacterState.CurrentSchemaVersion, loaded.Value.State.SchemaVersion);
        Assert.Empty(loaded.Value.State.Quests);
        Assert.True(
            (legacyState with { SchemaVersion = CharacterState.CurrentSchemaVersion })
                .ContentEquals(loaded.Value.State));

        var saved = await store.Characters.UpdateAsync(
            loaded.Value.WithState(
                loaded.Value.State with { Level = 6 },
                loaded.Value.ContentRevision,
                TestData.Updated,
                TestData.Updated),
            loaded.Value.Version);
        Assert.True(saved.IsSuccess, Failure(saved));
        Assert.Equal(CharacterState.CurrentSchemaVersion, saved.Value.StateSchemaVersion);

        var reloaded = await store.Characters.GetAsync(character.Id);
        Assert.True(reloaded.IsSuccess, Failure(reloaded));
        Assert.Equal(6, reloaded.Value.State.Level);
        Assert.Equal(CharacterState.CurrentSchemaVersion, reloaded.Value.StateSchemaVersion);
    }

    [Fact]
    public async Task CorruptStateDocument_MapsToInvalidState()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var character = TestData.Character();
        await database.SeedAsync(character);

        await using (var context = database.CreateContext())
        {
            var row = await context.Characters.SingleAsync(stored => stored.Id == character.Id);
            row.StateJson = "{\"schemaVersion\":1}";
            await context.SaveChangesAsync();
        }

        await using var store = database.CreateStore();
        var result = await store.Characters.GetAsync(character.Id);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task Delete_RemovesTheRow()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var character = TestData.Character();
        await database.SeedAsync(character);

        await using var store = database.CreateStore();
        Assert.True((await store.Characters.DeleteAsync(character.Id)).IsSuccess);

        var missing = await store.Characters.GetAsync(character.Id);
        Assert.True(missing.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, missing.Error.Code);

        var again = await store.Characters.DeleteAsync(character.Id);
        Assert.Equal(PersistenceErrors.NotFound, again.Error.Code);
    }

    [Fact]
    public async Task Writes_HonourCancellation()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await using var store = database.CreateStore();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await store.Characters.CreateAsync(TestData.Character(), cancelled.Token));
    }

    private static string? Failure<T>(CryBits.Core.Results.Result<T> result) =>
        result.IsFailure ? result.Error.Message : null;
}
