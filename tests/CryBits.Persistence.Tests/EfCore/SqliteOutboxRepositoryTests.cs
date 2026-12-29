#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;
using CryBits.Persistence.Tests.Models;

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// The durable outbox against a real SQLite file.
/// </summary>
public sealed class SqliteOutboxRepositoryTests
{
    [Fact]
    public async Task Enqueue_Dequeue_OrdersByOccurredAtThenIdentity()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var later = TestData.Outbox(
            id: Guid.Parse("dddddddd-0000-0000-0000-000000000001"),
            occurredAt: TestData.Created.AddMinutes(1)
        );
        var first = TestData.Outbox(
            id: Guid.Parse("dddddddd-0000-0000-0000-000000000002"),
            occurredAt: TestData.Created
        );
        var second = TestData.Outbox(
            id: Guid.Parse("dddddddd-0000-0000-0000-000000000003"),
            occurredAt: TestData.Created
        );

        Assert.True((await store.Outbox.EnqueueAsync(later)).IsSuccess);
        Assert.True((await store.Outbox.EnqueueAsync(first)).IsSuccess);
        Assert.True((await store.Outbox.EnqueueAsync(second)).IsSuccess);

        var batch = await store.Outbox.DequeueBatchAsync(10);

        Assert.True(batch.IsSuccess, Failure(batch));
        Assert.Equal(3, batch.Value.Length);
        Assert.Equal(first.Id, batch.Value[0].Id);
        Assert.Equal(second.Id, batch.Value[1].Id);
        Assert.Equal(later.Id, batch.Value[2].Id);
    }

    [Fact]
    public async Task Dequeue_RespectsTheBatchSize()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        for (var index = 0; index < 5; index++)
        {
            Assert.True(
                (
                    await store.Outbox.EnqueueAsync(
                        TestData.Outbox(
                            id: Guid.Parse($"dddddddd-0000-0000-0000-00000000000{index}"),
                            occurredAt: TestData.Created.AddSeconds(index)
                        )
                    )
                ).IsSuccess
            );
        }

        var batch = await store.Outbox.DequeueBatchAsync(2);

        Assert.True(batch.IsSuccess);
        Assert.Equal(2, batch.Value.Length);
    }

    [Fact]
    public async Task Dequeue_RejectsANonPositiveBatch()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var result = await store.Outbox.DequeueBatchAsync(0);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task Enqueue_MapsARepeatedIdentityToDuplicate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        Assert.True((await store.Outbox.EnqueueAsync(TestData.Outbox())).IsSuccess);

        var duplicate = await store.Outbox.EnqueueAsync(TestData.Outbox());

        Assert.True(duplicate.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);
    }

    [Fact]
    public async Task Enqueue_RejectsAProcessedMessage()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var processed = TestData.Outbox() with { ProcessedAt = TestData.Updated };

        var result = await store.Outbox.EnqueueAsync(processed);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task MarkProcessed_RemovesTheMessageFromTheQueue()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var message = TestData.Outbox();
        Assert.True((await store.Outbox.EnqueueAsync(message)).IsSuccess);

        var processed = await store.Outbox.MarkProcessedAsync(message.Id, TestData.Updated);
        Assert.True(processed.IsSuccess, Failure(processed));

        var batch = await store.Outbox.DequeueBatchAsync(10);
        Assert.Empty(batch.Value);
    }

    [Fact]
    public async Task MarkProcessed_Twice_IsAContractViolation()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var message = TestData.Outbox();
        Assert.True((await store.Outbox.EnqueueAsync(message)).IsSuccess);
        Assert.True((await store.Outbox.MarkProcessedAsync(message.Id, TestData.Updated)).IsSuccess);

        var second = await store.Outbox.MarkProcessedAsync(message.Id, TestData.Updated);

        Assert.True(second.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, second.Error.Code);
    }

    [Fact]
    public async Task MarkFailed_AdvancesAttemptsAndSchedulesTheRetry()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var message = TestData.Outbox();
        Assert.True((await store.Outbox.EnqueueAsync(message)).IsSuccess);
        var retryAt = DateTimeOffset.UtcNow.AddMinutes(5);

        var failed = await store.Outbox.MarkFailedAsync(message.Id, TestData.Updated, "transport unavailable", retryAt);
        Assert.True(failed.IsSuccess, Failure(failed));

        var batch = await store.Outbox.DequeueBatchAsync(10);
        Assert.Empty(batch.Value);

        await using var context = database.CreateContext();
        var row = await context.OutboxMessages.FindAsync(message.Id);
        Assert.NotNull(row);
        Assert.Equal(1, row.Attempts);
        Assert.Equal("transport unavailable", row.LastError);
        Assert.Equal(retryAt, row.NextAttemptAt);
        Assert.Null(row.DeadLetteredAt);
    }

    [Fact]
    public async Task MarkFailed_DeadLettersAtMaxAttempts()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var message = TestData.Outbox();
        Assert.True((await store.Outbox.EnqueueAsync(message)).IsSuccess);

        for (var attempt = 0; attempt < OutboxMessage.MaxAttempts; attempt++)
        {
            var failed = await store.Outbox.MarkFailedAsync(message.Id, TestData.Updated, $"attempt {attempt}");
            Assert.True(failed.IsSuccess, Failure(failed));
        }

        var batch = await store.Outbox.DequeueBatchAsync(10);
        Assert.Empty(batch.Value);

        await using var context = database.CreateContext();
        var row = await context.OutboxMessages.FindAsync(message.Id);
        Assert.NotNull(row);
        Assert.Equal(OutboxMessage.MaxAttempts, row.Attempts);
        Assert.NotNull(row.DeadLetteredAt);
        Assert.Null(row.NextAttemptAt);

        var ack = await store.Outbox.MarkProcessedAsync(message.Id, TestData.Updated);
        Assert.Equal(PersistenceErrors.InvalidState, ack.Error.Code);
    }

    [Fact]
    public async Task MarkFailed_MissingMessage_ReturnsNotFound()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var result = await store.Outbox.MarkFailedAsync(
            Guid.Parse("dddddddd-0000-0000-0000-0000000000ff"),
            TestData.Updated
        );

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task EnqueueInsideATransaction_IsVisibleOnlyAfterCommit()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var writer = database.CreateStore();
        await using var observer = database.CreateStore();

        var transaction = await writer.UnitOfWork.BeginTransactionAsync();
        Assert.True(transaction.IsSuccess);

        var message = TestData.Outbox();
        Assert.True((await writer.Outbox.EnqueueAsync(message)).IsSuccess);

        var beforeCommit = await observer.Outbox.DequeueBatchAsync(10);
        Assert.Empty(beforeCommit.Value);

        Assert.True((await transaction.Value.CommitAsync()).IsSuccess);
        await transaction.Value.DisposeAsync();

        var afterCommit = await observer.Outbox.DequeueBatchAsync(10);
        Assert.Single(afterCommit.Value);
        Assert.Equal(message.Id, afterCommit.Value[0].Id);
    }

    private static string? Failure<T>(Core.Results.Result<T> result) => result.IsFailure ? result.Error.Message : null;

    private static string? Failure(Core.Results.Result result) => result.IsFailure ? result.Error.Message : null;
}
