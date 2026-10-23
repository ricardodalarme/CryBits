using CryBits.Persistence.Models;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// Party membership invariants against a real SQLite file.
/// </summary>
public sealed class SqlitePartyRepositoryTests
{
    [Fact]
    public async Task Create_GetByCharacter_RoundTripsTheRoster()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid[] characters = [TestData.CharacterId, TestData.OtherCharacterId, TestData.ThirdCharacterId];
        await SeedCharactersAsync(database, characters);

        await using var store = database.CreateStore();
        var party = TestData.Party(
            members: [TestData.CharacterId, TestData.OtherCharacterId, TestData.ThirdCharacterId]);

        var created = await store.Parties.CreateAsync(party);
        Assert.True(created.IsSuccess, Failure(created));
        Assert.Equal(3, created.Value.MemberCount);
        Assert.Equal(0, created.Value.Version);

        var loaded = await store.Parties.GetByCharacterAsync(TestData.OtherCharacterId);
        Assert.True(loaded.IsSuccess, Failure(loaded));
        Assert.True(created.Value.ContentEquals(loaded.Value));
        Assert.Equal([TestData.CharacterId, TestData.OtherCharacterId, TestData.ThirdCharacterId], loaded.Value.MemberCharacterIds);
    }

    [Fact]
    public async Task Create_MapsAnExistingPartyIdentityToDuplicate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId, TestData.OtherCharacterId);

        await using var store = database.CreateStore();
        Assert.True((await store.Parties.CreateAsync(TestData.Party())).IsSuccess);

        var duplicate = await store.Parties.CreateAsync(
            TestData.Party(leader: TestData.OtherCharacterId));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);
    }

    [Fact]
    public async Task Create_RejectsAMemberThatAlreadyBelongsToAnotherParty()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId, TestData.OtherCharacterId);

        await using var store = database.CreateStore();
        Assert.True((await store.Parties.CreateAsync(TestData.Party())).IsSuccess);

        var other = TestData.Party(
            id: Guid.Parse("66666666-0000-0000-0000-000000000099"),
            leader: TestData.OtherCharacterId,
            members: [TestData.CharacterId, TestData.OtherCharacterId]);
        var result = await store.Parties.CreateAsync(other);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, result.Error.Code);

        var stillSingle = await store.Parties.GetByCharacterAsync(TestData.CharacterId);
        Assert.True(stillSingle.IsSuccess);
        Assert.Equal(TestData.PartyId, stillSingle.Value.Id);
    }

    [Fact]
    public async Task Create_RejectsAMemberThatDoesNotExist()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId);

        await using var store = database.CreateStore();
        var result = await store.Parties.CreateAsync(
            TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]));

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task AddMember_AdvancesTheVersion()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId, TestData.OtherCharacterId);
        await using var store = database.CreateStore();
        var created = await store.Parties.CreateAsync(TestData.Party());
        Assert.True(created.IsSuccess);

        var result = await store.Parties.AddMemberAsync(
            TestData.PartyId,
            TestData.OtherCharacterId,
            created.Value.Version);

        Assert.True(result.IsSuccess, Failure(result));
        Assert.Equal(1, result.Value.Version);
        Assert.True(result.Value.IsMember(TestData.OtherCharacterId));
        Assert.True(result.Value.IsLeader(TestData.CharacterId));
    }

    [Fact]
    public async Task AddMember_WithAStaleVersion_Conflicts()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid[] characters = [TestData.CharacterId, TestData.OtherCharacterId, TestData.ThirdCharacterId];
        await SeedCharactersAsync(database, characters);
        await using var store = database.CreateStore();
        var created = await store.Parties.CreateAsync(TestData.Party());
        Assert.True(created.IsSuccess);

        var winner = await store.Parties.AddMemberAsync(
            TestData.PartyId,
            TestData.OtherCharacterId,
            expectedVersion: 0);
        Assert.True(winner.IsSuccess);

        var loser = await store.Parties.AddMemberAsync(
            TestData.PartyId,
            TestData.ThirdCharacterId,
            expectedVersion: 0);

        Assert.True(loser.IsFailure);
        Assert.Equal(PersistenceErrors.Conflict, loser.Error.Code);

        var stored = await store.Parties.GetByCharacterAsync(TestData.CharacterId);
        Assert.False(stored.Value.IsMember(TestData.ThirdCharacterId));
        Assert.Equal(1, stored.Value.Version);
    }

    [Fact]
    public async Task AddMember_Twice_MapsToDuplicate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId, TestData.OtherCharacterId);
        await using var store = database.CreateStore();
        var created = await store.Parties.CreateAsync(TestData.Party());
        Assert.True(created.IsSuccess);

        var first = await store.Parties.AddMemberAsync(
            TestData.PartyId,
            TestData.OtherCharacterId,
            expectedVersion: 0);
        Assert.True(first.IsSuccess);

        var second = await store.Parties.AddMemberAsync(
            TestData.PartyId,
            TestData.OtherCharacterId,
            expectedVersion: 1);

        Assert.True(second.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, second.Error.Code);
    }

    [Fact]
    public async Task AddMember_InAnAmbientTransaction_RollsBackTheMembershipWhenTheGuardFails()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId, TestData.OtherCharacterId);
        await using var store = database.CreateStore();
        Assert.True((await store.Parties.CreateAsync(TestData.Party())).IsSuccess);

        // Fail the version-guarded header update after the membership insert has run.
        await database.ExecuteSqlAsync(
            """
            CREATE TRIGGER fail_party_version
            BEFORE UPDATE ON parties
            WHEN NEW."Version" <> OLD."Version"
            BEGIN
                SELECT RAISE(ABORT, 'forced party version failure');
            END;
            """);

        var transaction = await store.UnitOfWork.BeginTransactionAsync();
        Assert.True(transaction.IsSuccess, "The ambient transaction should open.");

        var result = await store.Parties.AddMemberAsync(
            TestData.PartyId,
            TestData.OtherCharacterId,
            expectedVersion: 0);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.Unavailable, result.Error.Code);
        Assert.True((await transaction.Value.CommitAsync()).IsSuccess);
        await transaction.Value.DisposeAsync();

        var stored = await store.Parties.GetByCharacterAsync(TestData.CharacterId);
        Assert.True(stored.IsSuccess, Failure(stored));
        Assert.False(stored.Value.IsMember(TestData.OtherCharacterId));
        Assert.Equal(0, stored.Value.Version);
    }

    [Fact]
    public async Task RemoveMember_AdvancesTheVersion()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId, TestData.OtherCharacterId);
        await using var store = database.CreateStore();
        Assert.True((await store.Parties.CreateAsync(
            TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]))).IsSuccess);

        var result = await store.Parties.RemoveMemberAsync(TestData.PartyId, TestData.OtherCharacterId);

        Assert.True(result.IsSuccess, Failure(result));
        Assert.False(result.Value.IsMember(TestData.OtherCharacterId));
        Assert.Equal(1, result.Value.Version);

        var missing = await store.Parties.GetByCharacterAsync(TestData.OtherCharacterId);
        Assert.True(missing.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, missing.Error.Code);
    }

    [Fact]
    public async Task RemoveMember_RejectsTheLeader()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId, TestData.OtherCharacterId);
        await using var store = database.CreateStore();
        Assert.True((await store.Parties.CreateAsync(
            TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]))).IsSuccess);

        var result = await store.Parties.RemoveMemberAsync(TestData.PartyId, TestData.CharacterId);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task RemoveMember_ThatIsNotAMember_ReturnsNotFound()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId, TestData.OtherCharacterId);
        await using var store = database.CreateStore();
        Assert.True((await store.Parties.CreateAsync(TestData.Party())).IsSuccess);

        var result = await store.Parties.RemoveMemberAsync(TestData.PartyId, TestData.OtherCharacterId);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task Delete_RemovesThePartyAndItsMembership()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId, TestData.OtherCharacterId);
        await using var store = database.CreateStore();
        Assert.True((await store.Parties.CreateAsync(
            TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]))).IsSuccess);

        Assert.True((await store.Parties.DeleteAsync(TestData.PartyId)).IsSuccess);

        var missing = await store.Parties.GetByCharacterAsync(TestData.CharacterId);
        Assert.Equal(PersistenceErrors.NotFound, missing.Error.Code);

        var again = await store.Parties.DeleteAsync(TestData.PartyId);
        Assert.Equal(PersistenceErrors.NotFound, again.Error.Code);
    }

    [Fact]
    public async Task MissingParty_AddMember_ReturnsNotFound()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await SeedCharactersAsync(database, TestData.CharacterId);

        await using var store = database.CreateStore();
        var result = await store.Parties.AddMemberAsync(
            Guid.Parse("66666666-0000-0000-0000-0000000000aa"),
            TestData.CharacterId,
            expectedVersion: 0);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, result.Error.Code);
    }

    private static async Task SeedCharactersAsync(SqliteTestDatabase database, params Guid[] characterIds)
    {
        var account = TestData.Account(usernameNormalized: "party", id: TestData.AccountId);
        var first = true;
        foreach (var characterId in characterIds)
        {
            var name = $"char{characterId.ToString("N")[..8]}";
            await database.SeedAsync(
                TestData.Character(
                    id: characterId,
                    accountId: account.Id,
                    nameNormalized: name,
                    nameDisplay: name),
                first ? account : null);
            first = false;
        }
    }

    private static string? Failure<T>(CryBits.Core.Results.Result<T> result) =>
        result.IsFailure ? result.Error.Message : null;
}
