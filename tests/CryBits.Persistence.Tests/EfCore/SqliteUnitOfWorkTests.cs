#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

using CryBits.Persistence.Records;
using CryBits.Persistence.Tests.Models;

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// The unit of work and its explicit transaction lifecycle.
/// </summary>
public sealed class SqliteUnitOfWorkTests
{
    [Fact]
    public async Task Commit_MakesStagedWritesDurable()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var writer = database.CreateStore();
        await using var reader = database.CreateStore();

        var transaction = await writer.UnitOfWork.BeginTransactionAsync();
        Assert.True(transaction.IsSuccess, "The transaction should open.");
        Assert.True((await writer.Accounts.CreateAsync(TestData.Account())).IsSuccess);

        var before = await reader.Accounts.GetAsync(TestData.AccountId);
        Assert.True(before.IsFailure);

        Assert.True((await transaction.Value.CommitAsync()).IsSuccess);
        await transaction.Value.DisposeAsync();

        var after = await reader.Accounts.GetAsync(TestData.AccountId);
        Assert.True(after.IsSuccess);
    }

    [Fact]
    public async Task Rollback_DiscardsStagedWrites()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var transaction = await store.UnitOfWork.BeginTransactionAsync();
        Assert.True((await store.Accounts.CreateAsync(TestData.Account())).IsSuccess);

        Assert.True((await transaction.Value.RollbackAsync()).IsSuccess);
        await transaction.Value.DisposeAsync();

        var after = await store.Accounts.GetAsync(TestData.AccountId);
        Assert.True(after.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, after.Error.Code);
    }

    [Fact]
    public async Task DisposeWithoutCommit_RollsBack()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        await using (var transaction = await BeginAsync(store))
        {
            Assert.True((await store.Accounts.CreateAsync(TestData.Account())).IsSuccess);
        }

        var after = await store.Accounts.GetAsync(TestData.AccountId);
        Assert.Equal(PersistenceErrors.NotFound, after.Error.Code);
    }

    [Fact]
    public async Task NestedTransaction_IsRejected()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        await using var transaction = await BeginAsync(store);
        var nested = await store.UnitOfWork.BeginTransactionAsync();

        Assert.True(nested.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, nested.Error.Code);
    }

    [Fact]
    public async Task CommittingTwice_IsRejected()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var transaction = await BeginAsync(store);

        Assert.True((await transaction.CommitAsync()).IsSuccess);
        var second = await transaction.CommitAsync();
        await transaction.DisposeAsync();

        Assert.True(second.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, second.Error.Code);
    }

    [Fact]
    public async Task SaveChanges_WithNothingStaged_Succeeds()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var result = await store.UnitOfWork.SaveChangesAsync();

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    [Fact]
    public async Task ANewTransactionCanStartAfterThePreviousOneCompleted()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var first = await BeginAsync(store);
        Assert.True((await first.CommitAsync()).IsSuccess);
        await first.DisposeAsync();

        await using var second = await BeginAsync(store);
        Assert.True((await second.CommitAsync()).IsSuccess);
    }

    private static async Task<Persistence.Transactions.ITransaction> BeginAsync(
        EntityFrameworkCore.EfPersistenceStore store
    )
    {
        var result = await store.UnitOfWork.BeginTransactionAsync();
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        return result.Value;
    }
}
