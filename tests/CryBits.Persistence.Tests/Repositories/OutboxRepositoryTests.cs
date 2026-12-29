using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;
using CryBits.Persistence.Tests.Models;
using CryBits.Persistence.Tests.Repositories.Fakes;

namespace CryBits.Persistence.Tests.Repositories;

/// <summary>Verifies outbox enqueue, drain, acknowledgement, and attempt accounting.</summary>
public sealed class OutboxRepositoryTests
{
    /// <summary>Pending messages are drained oldest first, bounded by the batch size.</summary>
    [Fact]
    public async Task Enqueue_and_dequeue_batch_orders_pending_messages()
    {
        var repository = new InMemoryOutboxRepository();
        var first = TestData.Outbox(occurredAt: TestData.Created);
        var second = TestData.Outbox(
            id: Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
            occurredAt: TestData.Created.AddSeconds(1),
            type: "level.up"
        );

        await repository.EnqueueAsync(second, TestContext.Current.CancellationToken);
        await repository.EnqueueAsync(first, TestContext.Current.CancellationToken);

        var batch = await repository.DequeueBatchAsync(10, TestContext.Current.CancellationToken);

        Assert.True(batch.IsSuccess);
        Assert.Equal(2, batch.Value.Length);
        Assert.Equal(first.Id, batch.Value[0].Id);
        Assert.Equal(second.Id, batch.Value[1].Id);

        var limited = await repository.DequeueBatchAsync(1, TestContext.Current.CancellationToken);
        Assert.Single(limited.Value);
        Assert.Equal(first.Id, limited.Value[0].Id);
    }

    /// <summary>A processed message leaves the pending batch and keeps its first acknowledgement time.</summary>
    [Fact]
    public async Task Mark_processed_removes_the_message_from_the_pending_batch()
    {
        var repository = new InMemoryOutboxRepository();
        var message = TestData.Outbox();
        await repository.EnqueueAsync(message, TestContext.Current.CancellationToken);

        var marked = await repository.MarkProcessedAsync(
            message.Id,
            TestData.Updated,
            TestContext.Current.CancellationToken
        );
        var repeated = await repository.MarkProcessedAsync(
            message.Id,
            TestData.Updated.AddMinutes(1),
            TestContext.Current.CancellationToken
        );

        Assert.True(marked.IsSuccess);
        Assert.True(repeated.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, repeated.Error.Code);

        var batch = await repository.DequeueBatchAsync(10, TestContext.Current.CancellationToken);
        Assert.Empty(batch.Value);
    }

    /// <summary>A failed attempt increments the count and keeps the message pending.</summary>
    [Fact]
    public async Task Mark_failed_increments_attempts_and_keeps_pending()
    {
        var repository = new InMemoryOutboxRepository();
        var message = TestData.Outbox();
        await repository.EnqueueAsync(message, TestContext.Current.CancellationToken);

        var failed = await repository.MarkFailedAsync(
            message.Id,
            TestData.Updated,
            "first failure",
            null,
            TestContext.Current.CancellationToken
        );
        var failedAgain = await repository.MarkFailedAsync(
            message.Id,
            TestData.Updated,
            "second failure",
            TestData.Updated.AddMinutes(1),
            TestContext.Current.CancellationToken
        );

        Assert.True(failed.IsSuccess);
        Assert.True(failedAgain.IsSuccess);

        var batch = await repository.DequeueBatchAsync(10, TestContext.Current.CancellationToken);
        Assert.Single(batch.Value);
        Assert.Equal(2, batch.Value[0].Attempts);
        Assert.False(batch.Value[0].IsProcessed);
        Assert.Equal("second failure", batch.Value[0].LastError);
        Assert.Equal(TestData.Updated.AddMinutes(1), batch.Value[0].NextAttemptAt);
    }

    /// <summary>A duplicate identity returns duplicate and never replaces the stored message.</summary>
    [Fact]
    public async Task Duplicate_enqueue_returns_duplicate()
    {
        var repository = new InMemoryOutboxRepository();
        var message = TestData.Outbox();
        await repository.EnqueueAsync(message, TestContext.Current.CancellationToken);

        var duplicate = await repository.EnqueueAsync(
            message with
            {
                Type = "other",
            },
            TestContext.Current.CancellationToken
        );

        Assert.True(duplicate.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);

        var batch = await repository.DequeueBatchAsync(10, TestContext.Current.CancellationToken);
        Assert.Equal("trade.committed", batch.Value[0].Type);
    }

    /// <summary>Enqueuing an already processed message or a non-positive batch is an invalid state.</summary>
    [Fact]
    public async Task Invalid_enqueue_and_batch_return_invalid_state()
    {
        var repository = new InMemoryOutboxRepository();

        var processed = await repository.EnqueueAsync(
            TestData.Outbox().MarkProcessed(TestData.Updated),
            TestContext.Current.CancellationToken
        );
        var emptyBatch = await repository.DequeueBatchAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal(PersistenceErrors.InvalidState, processed.Error.Code);
        Assert.Equal(PersistenceErrors.InvalidState, emptyBatch.Error.Code);
    }

    /// <summary>A processed message cannot be marked failed again.</summary>
    [Fact]
    public async Task Mark_failed_on_a_processed_message_returns_invalid_state()
    {
        var repository = new InMemoryOutboxRepository();
        var message = TestData.Outbox();
        await repository.EnqueueAsync(message, TestContext.Current.CancellationToken);
        await repository.MarkProcessedAsync(message.Id, TestData.Updated, TestContext.Current.CancellationToken);

        var failed = await repository.MarkFailedAsync(
            message.Id,
            TestData.Updated,
            "late",
            null,
            TestContext.Current.CancellationToken
        );
        var repeatedProcessed = await repository.MarkProcessedAsync(
            message.Id,
            TestData.Updated.AddMinutes(1),
            TestContext.Current.CancellationToken
        );

        Assert.True(failed.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, failed.Error.Code);
        Assert.Equal(PersistenceErrors.InvalidState, repeatedProcessed.Error.Code);
    }

    /// <summary>Marking an unknown message returns not-found instead of throwing.</summary>
    [Fact]
    public async Task Marking_an_unknown_message_returns_not_found()
    {
        var repository = new InMemoryOutboxRepository();
        var missingId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

        var processed = await repository.MarkProcessedAsync(
            missingId,
            TestData.Updated,
            TestContext.Current.CancellationToken
        );
        var failed = await repository.MarkFailedAsync(
            missingId,
            TestData.Updated,
            "missing",
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(PersistenceErrors.NotFound, processed.Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, failed.Error.Code);
    }

    /// <summary>An empty queue and a negative batch are reported deterministically.</summary>
    [Fact]
    public async Task Empty_queue_and_negative_batch_are_reported()
    {
        var repository = new InMemoryOutboxRepository();

        var empty = await repository.DequeueBatchAsync(5, TestContext.Current.CancellationToken);
        var negative = await repository.DequeueBatchAsync(-1, TestContext.Current.CancellationToken);

        Assert.True(empty.IsSuccess);
        Assert.Empty(empty.Value);
        Assert.Equal(PersistenceErrors.InvalidState, negative.Error.Code);
    }

    /// <summary>Equal timestamps break ties by message identity.</summary>
    [Fact]
    public async Task Dequeue_ties_break_by_occurred_at_then_identity()
    {
        var repository = new InMemoryOutboxRepository();
        var low = TestData.Outbox(id: TestData.CharacterId, occurredAt: TestData.Created);
        var high = TestData.Outbox(id: TestData.ThirdCharacterId, occurredAt: TestData.Created);

        await repository.EnqueueAsync(high, TestContext.Current.CancellationToken);
        await repository.EnqueueAsync(low, TestContext.Current.CancellationToken);

        var batch = await repository.DequeueBatchAsync(10, TestContext.Current.CancellationToken);

        Assert.Equal(low.Id, batch.Value[0].Id);
        Assert.Equal(high.Id, batch.Value[1].Id);
    }

    /// <summary>A dead-lettered message leaves the queue but is retained, and cannot be re-acknowledged.</summary>
    [Fact]
    public async Task Dead_lettered_messages_leave_the_queue_and_are_retained()
    {
        var repository = new InMemoryOutboxRepository();
        var message = TestData.Outbox();
        await repository.EnqueueAsync(message, TestContext.Current.CancellationToken);

        for (var attempt = 1; attempt <= OutboxMessage.MaxAttempts; attempt++)
        {
            var failed = await repository.MarkFailedAsync(
                message.Id,
                TestData.Updated,
                "poison",
                null,
                TestContext.Current.CancellationToken
            );
            Assert.True(failed.IsSuccess);
        }

        var batch = await repository.DequeueBatchAsync(10, TestContext.Current.CancellationToken);
        var acknowledge = await repository.MarkProcessedAsync(
            message.Id,
            TestData.Updated,
            TestContext.Current.CancellationToken
        );
        var enqueueAgain = await repository.EnqueueAsync(
            TestData.Outbox() with
            {
                DeadLetteredAt = TestData.Updated,
            },
            TestContext.Current.CancellationToken
        );

        Assert.Empty(batch.Value);
        Assert.Equal(PersistenceErrors.InvalidState, acknowledge.Error.Code);
        Assert.Equal(PersistenceErrors.InvalidState, enqueueAgain.Error.Code);
    }

    /// <summary>A pre-cancelled token cancels every outbox operation.</summary>
    [Fact]
    public async Task Cancelled_token_is_observed_on_every_member()
    {
        var repository = new InMemoryOutboxRepository();
        var token = new CancellationToken(canceled: true);
        var message = TestData.Outbox();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.EnqueueAsync(message, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.DequeueBatchAsync(1, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.MarkProcessedAsync(message.Id, TestData.Updated, token)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.MarkFailedAsync(message.Id, TestData.Updated, "error", null, token)
        );
    }
}
