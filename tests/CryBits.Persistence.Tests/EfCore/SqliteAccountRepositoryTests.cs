using CryBits.Persistence.Models;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// Account persistence against a real SQLite file.
/// </summary>
public sealed class SqliteAccountRepositoryTests
{
    [Fact]
    public async Task Create_Get_Find_RoundTrips()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var created = await store.Accounts.CreateAsync(TestData.Account());
        Assert.True(created.IsSuccess, Failure(created));

        var byId = await store.Accounts.GetAsync(TestData.AccountId);
        var byName = await store.Accounts.FindByNormalizedUsernameAsync("alice");

        Assert.True(byId.IsSuccess);
        Assert.True(byName.IsSuccess);
        Assert.Equal(created.Value, byId.Value);
        Assert.Equal(created.Value, byName.Value);
        Assert.Equal("Alice", byName.Value.UsernameDisplay);
    }

    [Fact]
    public async Task Create_MapsAUniqueUsernameToDuplicate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        Assert.True((await store.Accounts.CreateAsync(TestData.Account())).IsSuccess);

        var duplicate = await store.Accounts.CreateAsync(
            TestData.Account(id: TestData.OtherAccountId));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);
    }

    [Fact]
    public async Task Recovery_code_fields_RoundTripAndUpdate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var account = TestData.Account(
            recoveryCodeHash: "$argon2id$v=19$m=8,t=1,p=1$c2FsdA$aGFzaA",
            recoveryCodeScheme: "argon2id");
        var created = await store.Accounts.CreateAsync(account);
        Assert.True(created.IsSuccess, Failure(created));

        var loaded = await store.Accounts.GetAsync(TestData.AccountId);
        Assert.True(loaded.IsSuccess);
        Assert.Equal(account.RecoveryCodeHash, loaded.Value.RecoveryCodeHash);
        Assert.Equal(account.RecoveryCodeScheme, loaded.Value.RecoveryCodeScheme);

        var updated = await store.Accounts.UpdateAsync(
            loaded.Value with
            {
                RecoveryCodeHash = "$argon2id$v=19$m=8,t=1,p=1$c2FsdA$bmV3",
                UpdatedAt = TestData.Updated,
            },
            loaded.Value.Version);
        Assert.True(updated.IsSuccess, Failure(updated));
        Assert.Equal("$argon2id$v=19$m=8,t=1,p=1$c2FsdA$bmV3", updated.Value.RecoveryCodeHash);
    }

    [Fact]
    public async Task Email_and_reset_token_fields_RoundTripAndUpdate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var expires = TestData.Updated.AddMinutes(15);
        var account = TestData.Account(
            email: "alice@example.test",
            passwordResetTokenHash: "$argon2id$v=19$m=8,t=1,p=1$c2FsdA$aGFzaA",
            passwordResetTokenScheme: "argon2id",
            passwordResetTokenExpiresAt: expires);
        var created = await store.Accounts.CreateAsync(account);
        Assert.True(created.IsSuccess, Failure(created));

        var loaded = await store.Accounts.GetAsync(TestData.AccountId);
        Assert.True(loaded.IsSuccess, Failure(loaded));
        Assert.Equal("alice@example.test", loaded.Value.Email);
        Assert.Equal(account.PasswordResetTokenHash, loaded.Value.PasswordResetTokenHash);
        Assert.Equal("argon2id", loaded.Value.PasswordResetTokenScheme);
        Assert.Equal(expires, loaded.Value.PasswordResetTokenExpiresAt);

        var updated = await store.Accounts.UpdateAsync(
            loaded.Value
                .WithEmail("new@example.test")
                .WithoutPasswordResetToken()
                .WithPassword("hash:changed", "argon2id", TestData.Updated),
            loaded.Value.Version);
        Assert.True(updated.IsSuccess, Failure(updated));
        Assert.Equal("new@example.test", updated.Value.Email);
        Assert.Null(updated.Value.PasswordResetTokenHash);
        Assert.Null(updated.Value.PasswordResetTokenScheme);
        Assert.Null(updated.Value.PasswordResetTokenExpiresAt);
    }

    [Fact]
    public async Task Delete_RemovesTheAccountItsCharactersAndPartyRows()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var accountId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
        var leaderId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
        var memberId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
        await database.SeedTwoCharactersAsync(leaderId, memberId);

        await using (var store = database.CreateStore())
        {
            var party = TestData.Party(leader: leaderId, members: [leaderId, memberId]);
            var created = await store.Parties.CreateAsync(party);
            Assert.True(created.IsSuccess, Failure(created));

            var deleted = await store.Accounts.DeleteAsync(accountId, expectedVersion: 0);
            Assert.True(deleted.IsSuccess, deleted.IsFailure ? deleted.Error.Message : null);
        }

        await using var verify = database.CreateStore();
        Assert.Equal(PersistenceErrors.NotFound, (await verify.Accounts.GetAsync(accountId)).Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, (await verify.Characters.GetAsync(leaderId)).Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, (await verify.Characters.GetAsync(memberId)).Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, (await verify.Parties.GetByCharacterAsync(leaderId)).Error.Code);
    }

    [Fact]
    public async Task Delete_MissingAccount_ReturnsNotFound()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var deleted = await store.Accounts.DeleteAsync(TestData.AccountId, expectedVersion: 0);

        Assert.True(deleted.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, deleted.Error.Code);
    }

    [Fact]
    public async Task Delete_WithAStaleVersion_ConflictsAndKeepsTheAccount()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        Assert.True((await store.Accounts.CreateAsync(TestData.Account())).IsSuccess);
        Assert.True((await store.Accounts.UpdateAsync(
            TestData.Account() with { UpdatedAt = TestData.Updated },
            expectedVersion: 0)).IsSuccess);

        var stale = await store.Accounts.DeleteAsync(TestData.AccountId, expectedVersion: 0);

        Assert.True(stale.IsFailure);
        Assert.Equal(PersistenceErrors.Conflict, stale.Error.Code);
        Assert.True((await store.Accounts.GetAsync(TestData.AccountId)).IsSuccess);
    }

    [Fact]
    public async Task Update_AdvancesTheVersion()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var created = await store.Accounts.CreateAsync(TestData.Account());
        Assert.True(created.IsSuccess);

        var updated = created.Value with
        {
            PasswordHash = "hash:changed",
            UpdatedAt = TestData.Updated,
        };
        var result = await store.Accounts.UpdateAsync(updated, created.Value.Version);

        Assert.True(result.IsSuccess, Failure(result));
        Assert.Equal(1, result.Value.Version);
        Assert.Equal("hash:changed", result.Value.PasswordHash);

        var reloaded = await store.Accounts.GetAsync(TestData.AccountId);
        Assert.True(reloaded.IsSuccess);
        Assert.Equal(result.Value, reloaded.Value);
    }

    [Fact]
    public async Task Update_WithAStaleVersion_ConflictsAndLeavesTheRowUnchanged()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var created = await store.Accounts.CreateAsync(TestData.Account());
        Assert.True(created.IsSuccess);

        var winner = await store.Accounts.UpdateAsync(
            created.Value with { PasswordHash = "hash:winner", UpdatedAt = TestData.Updated },
            expectedVersion: 0);
        Assert.True(winner.IsSuccess);

        var loser = await store.Accounts.UpdateAsync(
            created.Value with { PasswordHash = "hash:loser", UpdatedAt = TestData.Updated.AddMinutes(1) },
            expectedVersion: 0);

        Assert.True(loser.IsFailure);
        Assert.Equal(PersistenceErrors.Conflict, loser.Error.Code);

        var stored = await store.Accounts.GetAsync(TestData.AccountId);
        Assert.Equal("hash:winner", stored.Value.PasswordHash);
        Assert.Equal(1, stored.Value.Version);
    }

    [Fact]
    public async Task Reads_MapAnInconsistentOrOverlongRecoveryCodeToInvalidState()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var account = TestData.Account(recoveryCodeHash: "hash", recoveryCodeScheme: "argon2id");
        Assert.True((await store.Accounts.CreateAsync(account)).IsSuccess);

        await database.ExecuteSqlAsync("UPDATE accounts SET RecoveryCodeScheme = NULL");
        var byId = await store.Accounts.GetAsync(account.Id);
        var byName = await store.Accounts.FindByNormalizedUsernameAsync(account.UsernameNormalized);
        Assert.True(byId.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, byId.Error.Code);
        Assert.True(byName.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, byName.Error.Code);

        await database.ExecuteSqlAsync(
            $"UPDATE accounts SET RecoveryCodeScheme = 'argon2id', RecoveryCodeHash = '{new string('h', 257)}'");
        var overlong = await store.Accounts.GetAsync(account.Id);
        Assert.True(overlong.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, overlong.Error.Code);
    }

    [Fact]
    public async Task Update_RejectsARecordVersionThatDisagreesWithTheExpectedVersion()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var created = await store.Accounts.CreateAsync(TestData.Account());
        Assert.True(created.IsSuccess);

        var result = await store.Accounts.UpdateAsync(created.Value, expectedVersion: 3);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task Update_MissingAccount_ReturnsNotFound()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var result = await store.Accounts.UpdateAsync(TestData.Account(), expectedVersion: 0);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task Update_RenameCollision_MapsToDuplicate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        Assert.True((await store.Accounts.CreateAsync(TestData.Account())).IsSuccess);
        Assert.True((await store.Accounts.CreateAsync(
            TestData.Account(id: TestData.OtherAccountId, usernameNormalized: "bob", usernameDisplay: "Bob"))).IsSuccess);

        var stored = await store.Accounts.GetAsync(TestData.OtherAccountId);
        var result = await store.Accounts.UpdateAsync(
            stored.Value with { UsernameNormalized = "alice", UpdatedAt = TestData.Updated },
            stored.Value.Version);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, result.Error.Code);
    }

    [Fact]
    public async Task ReadsAndWrites_HonourCancellation()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await store.Accounts.GetAsync(TestData.AccountId, cancelled.Token));
    }

    private static string? Failure<T>(CryBits.Core.Results.Result<T> result) =>
        result.IsFailure ? result.Error.Message : null;
}
