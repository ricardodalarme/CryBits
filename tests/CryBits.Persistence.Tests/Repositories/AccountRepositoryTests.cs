using CryBits.Persistence.Records;
using CryBits.Persistence.Tests.Models;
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
            TestData.Account(id: TestData.OtherAccountId, usernameDisplay: "Alice II"),
            TestContext.Current.CancellationToken
        );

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
        var update = await repository.UpdateAsync(
            TestData.Account(id: missingId),
            0,
            TestContext.Current.CancellationToken
        );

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
            account with
            {
                UsernameDisplay = "Alice II",
                UpdatedAt = TestData.Updated,
            },
            0,
            TestContext.Current.CancellationToken
        );

        Assert.True(updated.IsSuccess);
        Assert.Equal(TestData.AccountId, updated.Value.Id);
        Assert.Equal("Alice II", updated.Value.UsernameDisplay);
        Assert.Equal(TestData.Updated, updated.Value.UpdatedAt);
        Assert.Equal(
            account.UsernameNormalized,
            (await repository.GetAsync(TestData.AccountId, TestContext.Current.CancellationToken))
                .Value
                .UsernameNormalized
        );
    }

    /// <summary>Renaming an account onto another account's normalized username returns duplicate.</summary>
    [Fact]
    public async Task Update_to_a_taken_username_returns_duplicate()
    {
        var repository = new InMemoryAccountRepository();
        await repository.CreateAsync(TestData.Account(), TestContext.Current.CancellationToken);
        var other = TestData.Account(id: TestData.OtherAccountId, usernameNormalized: "bran", usernameDisplay: "Bran");
        await repository.CreateAsync(other, TestContext.Current.CancellationToken);

        var renamed = await repository.UpdateAsync(
            other with
            {
                UsernameNormalized = "alice",
                UsernameDisplay = "Bran",
            },
            0,
            TestContext.Current.CancellationToken
        );

        Assert.True(renamed.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, renamed.Error.Code);
        Assert.Equal(
            "bran",
            (await repository.GetAsync(TestData.OtherAccountId, TestContext.Current.CancellationToken))
                .Value
                .UsernameNormalized
        );
    }

    /// <summary>The repository is the only owner of the version increment.</summary>
    [Fact]
    public async Task Update_increments_the_version_and_returns_the_stored_record()
    {
        var repository = new InMemoryAccountRepository();
        var account = TestData.Account();
        await repository.CreateAsync(account, TestContext.Current.CancellationToken);

        var updated = await repository.UpdateAsync(
            account with
            {
                UsernameDisplay = "Alice II",
                UpdatedAt = TestData.Updated,
            },
            account.Version,
            TestContext.Current.CancellationToken
        );

        Assert.True(updated.IsSuccess);
        Assert.Equal(1, updated.Value.Version);
        Assert.Equal(
            1,
            (await repository.GetAsync(TestData.AccountId, TestContext.Current.CancellationToken)).Value.Version
        );
    }

    /// <summary>A stale version returns conflict and does not overwrite the newer row.</summary>
    [Fact]
    public async Task Stale_update_returns_conflict_and_does_not_overwrite()
    {
        var repository = new InMemoryAccountRepository();
        var account = TestData.Account();
        await repository.CreateAsync(account, TestContext.Current.CancellationToken);
        await repository.UpdateAsync(
            account with
            {
                UsernameDisplay = "Alice II",
            },
            0,
            TestContext.Current.CancellationToken
        );

        var stale = await repository.UpdateAsync(
            account with
            {
                UsernameDisplay = "Lost",
            },
            0,
            TestContext.Current.CancellationToken
        );

        Assert.True(stale.IsFailure);
        Assert.Equal(PersistenceErrors.Conflict, stale.Error.Code);
        Assert.Equal(
            "Alice II",
            (await repository.GetAsync(TestData.AccountId, TestContext.Current.CancellationToken)).Value.UsernameDisplay
        );
    }

    /// <summary>A record version that disagrees with the expected version is an invalid state.</summary>
    [Fact]
    public async Task Inconsistent_record_version_is_invalid_state()
    {
        var repository = new InMemoryAccountRepository();
        var account = TestData.Account();
        await repository.CreateAsync(account, TestContext.Current.CancellationToken);

        var inconsistent = await repository.UpdateAsync(
            account with
            {
                Version = 5,
            },
            0,
            TestContext.Current.CancellationToken
        );
        var negative = await repository.UpdateAsync(account, -1, TestContext.Current.CancellationToken);

        Assert.Equal(PersistenceErrors.InvalidState, inconsistent.Error.Code);
        Assert.Equal(PersistenceErrors.InvalidState, negative.Error.Code);
    }

    /// <summary>A pre-cancelled token cancels every account operation before any storage work.</summary>
    [Fact]
    public async Task Cancelled_token_is_observed_on_every_member()
    {
        var repository = new InMemoryAccountRepository();
        var token = new CancellationToken(canceled: true);
        var account = TestData.Account();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.FindByNormalizedUsernameAsync("alice", token)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.GetAsync(TestData.AccountId, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.CreateAsync(account, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.UpdateAsync(account, 0, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.DeleteAsync(TestData.AccountId, 0, token)
        );
    }

    /// <summary>Deleting with a stale version returns conflict and keeps the row.</summary>
    [Fact]
    public async Task Stale_delete_returns_conflict_and_keeps_the_account()
    {
        var repository = new InMemoryAccountRepository();
        var account = TestData.Account();
        await repository.CreateAsync(account, TestContext.Current.CancellationToken);
        await repository.UpdateAsync(
            account with
            {
                UsernameDisplay = "Alice II",
            },
            account.Version,
            TestContext.Current.CancellationToken
        );

        var stale = await repository.DeleteAsync(
            TestData.AccountId,
            account.Version,
            TestContext.Current.CancellationToken
        );

        Assert.True(stale.IsFailure);
        Assert.Equal(PersistenceErrors.Conflict, stale.Error.Code);
        Assert.True((await repository.GetAsync(TestData.AccountId, TestContext.Current.CancellationToken)).IsSuccess);
    }

    /// <summary>Deleting at the stored version removes the account.</summary>
    [Fact]
    public async Task Delete_at_the_stored_version_removes_the_account()
    {
        var repository = new InMemoryAccountRepository();
        var account = TestData.Account();
        await repository.CreateAsync(account, TestContext.Current.CancellationToken);

        var deleted = await repository.DeleteAsync(
            TestData.AccountId,
            account.Version,
            TestContext.Current.CancellationToken
        );

        Assert.True(deleted.IsSuccess);
        Assert.Equal(
            PersistenceErrors.NotFound,
            (await repository.GetAsync(TestData.AccountId, TestContext.Current.CancellationToken)).Error.Code
        );
    }
}
