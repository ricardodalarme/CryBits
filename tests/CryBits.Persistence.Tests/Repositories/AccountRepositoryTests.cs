using CryBits.Persistence.Models;
using CryBits.Persistence.Tests.Repositories.Fakes;

namespace CryBits.Persistence.Tests.Repositories;

/// <summary>Verifies the account repository contract through an in-memory fake.</summary>
public sealed class AccountRepositoryTests
{
    /// <summary>An account is found by its normalized username after creation.</summary>
    [Fact]
    public async Task Find_by_normalized_username_round_trips()
    {
        var repository = new InMemoryAccountRepository();
        var account = TestData.Account();

        var created = await repository.CreateAsync(account, TestContext.Current.CancellationToken);
        var found = await repository.FindByNormalizedUsernameAsync("alice", TestContext.Current.CancellationToken);
        var byId = await repository.GetAsync(TestData.AccountId, TestContext.Current.CancellationToken);

        Assert.True(created.IsSuccess);
        Assert.True(found.IsSuccess);
        Assert.True(byId.IsSuccess);
        Assert.Equal(account, found.Value);
        Assert.Equal(account, byId.Value);
    }

    /// <summary>A duplicate normalized username returns duplicate, not an exception.</summary>
    [Fact]
    public async Task Duplicate_normalized_username_returns_duplicate()
    {
        var repository = new InMemoryAccountRepository();
        await repository.CreateAsync(TestData.Account(), TestContext.Current.CancellationToken);

        var duplicate = await repository.CreateAsync(
            TestData.Account(id: TestData.OtherAccountId, usernameDisplay: "Alice II"), TestContext.Current.CancellationToken);

        Assert.True(duplicate.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);
    }

    /// <summary>A missing account reports not-found for lookup and update.</summary>
    [Fact]
    public async Task Missing_account_reports_not_found()
    {
        var repository = new InMemoryAccountRepository();
        var missingId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

        var byName = await repository.FindByNormalizedUsernameAsync("nobody", TestContext.Current.CancellationToken);
        var byId = await repository.GetAsync(missingId, TestContext.Current.CancellationToken);
        var update = await repository.UpdateAsync(TestData.Account(id: missingId), TestContext.Current.CancellationToken);

        Assert.Equal(PersistenceErrors.NotFound, byName.Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, byId.Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, update.Error.Code);
    }

    /// <summary>Updating an account stores the new display name without changing its identity.</summary>
    [Fact]
    public async Task Update_preserves_identity_and_stores_changes()
    {
        var repository = new InMemoryAccountRepository();
        var account = TestData.Account();
        await repository.CreateAsync(account, TestContext.Current.CancellationToken);

        var updated = await repository.UpdateAsync(
            account with { UsernameDisplay = "Alice II", UpdatedAt = TestData.Updated }, TestContext.Current.CancellationToken);

        Assert.True(updated.IsSuccess);
        Assert.Equal(TestData.AccountId, updated.Value.Id);
        Assert.Equal("Alice II", updated.Value.UsernameDisplay);
        Assert.Equal(TestData.Updated, updated.Value.UpdatedAt);
        Assert.Equal(account.UsernameNormalized, (await repository.GetAsync(TestData.AccountId, TestContext.Current.CancellationToken)).Value.UsernameNormalized);
    }

    /// <summary>Renaming an account onto another account's normalized username returns duplicate.</summary>
    [Fact]
    public async Task Update_to_a_taken_username_returns_duplicate()
    {
        var repository = new InMemoryAccountRepository();
        await repository.CreateAsync(TestData.Account(), TestContext.Current.CancellationToken);
        var other = TestData.Account(
            id: TestData.OtherAccountId,
            usernameNormalized: "bran",
            usernameDisplay: "Bran");
        await repository.CreateAsync(other, TestContext.Current.CancellationToken);

        var renamed = await repository.UpdateAsync(
            other with { UsernameNormalized = "alice", UsernameDisplay = "Bran" }, TestContext.Current.CancellationToken);

        Assert.True(renamed.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, renamed.Error.Code);
        Assert.Equal("bran", (await repository.GetAsync(TestData.OtherAccountId, TestContext.Current.CancellationToken)).Value.UsernameNormalized);
    }
}
