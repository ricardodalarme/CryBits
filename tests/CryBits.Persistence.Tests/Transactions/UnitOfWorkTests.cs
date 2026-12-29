using CryBits.Persistence.Records;
using CryBits.Persistence.Tests.Transactions.Fakes;

namespace CryBits.Persistence.Tests.Transactions;

/// <summary>Verifies the unit-of-work flush/commit/rollback contract with an in-memory scope.</summary>
public sealed class UnitOfWorkTests
{
    /// <summary>SaveChanges inside a transaction flushes but does not make the change durable.</summary>
    [Fact]
    public async Task Save_changes_flushes_but_does_not_commit()
    {
        var unitOfWork = new InMemoryUnitOfWork();
        var started = await unitOfWork.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var transaction = started.Value;

        unitOfWork.Stage("character.save");
        var saved = await unitOfWork.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.True(started.IsSuccess);
        Assert.True(saved.IsSuccess);
        Assert.Empty(unitOfWork.Durable);
        Assert.Equal(["character.save"], unitOfWork.Pending);

        var committed = await transaction.CommitAsync(TestContext.Current.CancellationToken);

        Assert.True(committed.IsSuccess);
        Assert.Equal(["character.save"], unitOfWork.Durable);
        Assert.Empty(unitOfWork.Pending);
        Assert.Equal(1, unitOfWork.CommitCount);
        Assert.False(unitOfWork.HasOpenTransaction);
    }

    /// <summary>SaveChanges outside a transaction flushes directly, which is the implicit commit.</summary>
    [Fact]
    public async Task Save_changes_outside_a_transaction_is_immediately_durable()
    {
        var unitOfWork = new InMemoryUnitOfWork();
        unitOfWork.Stage("outbox.enqueue");

        var saved = await unitOfWork.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.True(saved.IsSuccess);
        Assert.Equal(["outbox.enqueue"], unitOfWork.Durable);
        Assert.Equal(1, unitOfWork.SaveCount);
    }

    /// <summary>Disposing an uncommitted transaction rolls the flushed changes back.</summary>
    [Fact]
    public async Task Dispose_without_commit_rolls_back()
    {
        var unitOfWork = new InMemoryUnitOfWork();
        var started = await unitOfWork.BeginTransactionAsync(TestContext.Current.CancellationToken);

        unitOfWork.Stage("trade.commit");
        await unitOfWork.SaveChangesAsync(TestContext.Current.CancellationToken);
        await started.Value.DisposeAsync();

        Assert.Empty(unitOfWork.Durable);
        Assert.Equal(1, unitOfWork.RollbackCount);
        Assert.False(unitOfWork.HasOpenTransaction);
    }

    /// <summary>RollbackAsync discards flushed changes and completes the transaction.</summary>
    [Fact]
    public async Task Rollback_discards_flushed_changes()
    {
        var unitOfWork = new InMemoryUnitOfWork();
        var started = await unitOfWork.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var transaction = started.Value;
        unitOfWork.Stage("character.save");
        await unitOfWork.SaveChangesAsync(TestContext.Current.CancellationToken);

        var rolledBack = await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        var repeated = await transaction.RollbackAsync(TestContext.Current.CancellationToken);

        Assert.True(rolledBack.IsSuccess);
        Assert.True(repeated.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, repeated.Error.Code);
        Assert.Empty(unitOfWork.Durable);
        Assert.Equal(1, unitOfWork.RollbackCount);
    }

    /// <summary>Nested transactions are unsupported.</summary>
    [Fact]
    public async Task Nested_transactions_are_rejected()
    {
        var unitOfWork = new InMemoryUnitOfWork();
        var started = await unitOfWork.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var transaction = started.Value;

        var nested = await unitOfWork.BeginTransactionAsync(TestContext.Current.CancellationToken);

        Assert.True(started.IsSuccess);
        Assert.True(nested.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, nested.Error.Code);
    }

    /// <summary>A pre-cancelled token cancels both unit-of-work members.</summary>
    [Fact]
    public async Task Cancelled_token_is_observed()
    {
        var unitOfWork = new InMemoryUnitOfWork();
        var token = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unitOfWork.BeginTransactionAsync(token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unitOfWork.SaveChangesAsync(token));
    }
}
