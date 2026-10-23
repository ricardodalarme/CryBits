using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Persistence.Models;
using CryBits.Persistence.Outbox;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// The outbox worker's process, retry, poison, and idempotency behavior.
/// </summary>
public sealed class OutboxWorkerTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Flush_ProcessesDueMessages()
    {
        var gateway = new FakeOutboxGateway();
        var message = TestData.Outbox();
        gateway.Seed(message);
        var worker = CreateWorker(gateway, (_, _) => Task.FromResult(OutboxProcessingResult.Ok()));

        var result = await worker.FlushAsync(WaitLimit);

        Assert.Equal(1, result.Processed);
        Assert.True(gateway.Stored(message.Id).IsProcessed);
    }

    [Fact]
    public async Task RetryableFailure_AdvancesAttemptsAndSchedulesBackoff()
    {
        var gateway = new FakeOutboxGateway();
        var message = TestData.Outbox();
        gateway.Seed(message);
        var worker = CreateWorker(
            gateway,
            (_, _) => Task.FromResult(OutboxProcessingResult.Failure("transport down")),
            baseRetryDelay: TimeSpan.FromMinutes(1));

        var result = await worker.FlushAsync(WaitLimit);

        Assert.Equal(1, result.Retried);
        var stored = gateway.Stored(message.Id);
        Assert.Equal(1, stored.Attempts);
        Assert.Equal("transport down", stored.LastError);
        Assert.NotNull(stored.NextAttemptAt);
        Assert.True(stored.NextAttemptAt > DateTimeOffset.UtcNow);
        Assert.False(stored.IsProcessed);
        Assert.False(stored.IsDeadLettered);
    }

    [Fact]
    public async Task Retry_IsSkippedUntilItIsDue()
    {
        var gateway = new FakeOutboxGateway();
        var message = TestData.Outbox();
        gateway.Seed(message);
        var worker = CreateWorker(
            gateway,
            (_, _) => Task.FromResult(OutboxProcessingResult.Failure("transport down")),
            baseRetryDelay: TimeSpan.FromMinutes(1));

        Assert.True((await worker.FlushAsync(WaitLimit)).Retried == 1);

        var second = await worker.FlushAsync(WaitLimit);

        Assert.Equal(0, second.Total);
        Assert.Equal(1, gateway.Stored(message.Id).Attempts);
    }

    [Fact]
    public async Task NonRetryableFailure_IsDeadLetteredImmediately()
    {
        var gateway = new FakeOutboxGateway();
        var message = TestData.Outbox();
        gateway.Seed(message);
        var worker = CreateWorker(
            gateway,
            (_, _) => Task.FromResult(OutboxProcessingResult.Failure("malformed payload", isRetryable: false)));

        var result = await worker.FlushAsync(WaitLimit);

        Assert.Equal(1, result.DeadLettered);
        var stored = gateway.Stored(message.Id);
        Assert.True(stored.IsDeadLettered);
        Assert.Equal(1, stored.Attempts);
        Assert.Null(stored.NextAttemptAt);
    }

    [Fact]
    public async Task PoisonMessage_IsDeadLetteredAtMaxAttempts()
    {
        var gateway = new FakeOutboxGateway();
        var message = TestData.Outbox() with { Attempts = OutboxMessage.MaxAttempts - 1 };
        gateway.Seed(message);
        var worker = CreateWorker(
            gateway,
            (_, _) => Task.FromResult(OutboxProcessingResult.Failure("still failing")),
            baseRetryDelay: TimeSpan.FromMilliseconds(1));

        var result = await worker.FlushAsync(WaitLimit);

        Assert.Equal(1, result.DeadLettered);
        var stored = gateway.Stored(message.Id);
        Assert.True(stored.IsDeadLettered);
        Assert.Equal(OutboxMessage.MaxAttempts, stored.Attempts);
    }

    [Fact]
    public async Task ProcessorException_IsTreatedAsARetryableFailure()
    {
        var gateway = new FakeOutboxGateway();
        var message = TestData.Outbox();
        gateway.Seed(message);
        var worker = CreateWorker(
            gateway,
            (_, _) => throw new InvalidOperationException("consumer crashed"),
            baseRetryDelay: TimeSpan.FromMinutes(1));

        var result = await worker.FlushAsync(WaitLimit);

        Assert.Equal(1, result.Retried);
        Assert.Equal("consumer crashed", gateway.Stored(message.Id).LastError);
    }

    [Fact]
    public async Task AcknowledgingAnAlreadyProcessedMessage_IsIdempotent()
    {
        var gateway = new FakeOutboxGateway();
        var message = TestData.Outbox();
        gateway.Seed(message);
        gateway.MarkProcessedOverride = id =>
        {
            gateway.ForceProcessed(id, DateTimeOffset.UtcNow);
            return CryBits.Core.Results.Result.Fail(
                PersistenceErrors.InvalidStateError("Another drain completed the message."));
        };
        var outcomes = new List<OutboxProcessingOutcome>();
        var worker = CreateWorker(
            gateway,
            (_, _) => Task.FromResult(OutboxProcessingResult.Ok()),
            observer: outcomes.Add);

        var result = await worker.FlushAsync(WaitLimit);

        Assert.Equal(1, result.Processed);
        Assert.Equal(0, result.Failed);
        Assert.Contains(outcomes, outcome =>
            outcome.Disposition == OutboxProcessingDisposition.AlreadyProcessed);
    }

    [Fact]
    public async Task RunAsync_ProcessesMessagesUntilCancelled()
    {
        var gateway = new FakeOutboxGateway();
        var message = TestData.Outbox();
        gateway.Seed(message);
        var processed = new TaskCompletionSource<OutboxProcessingOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = CreateWorker(
            gateway,
            (_, _) => Task.FromResult(OutboxProcessingResult.Ok()),
            pollInterval: TimeSpan.FromMilliseconds(5),
            observer: outcome => processed.TrySetResult(outcome));
        using var stop = new CancellationTokenSource();

        var run = worker.RunAsync(stop.Token);
        var outcome = await processed.Task.WaitAsync(WaitLimit);
        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);

        Assert.Equal(OutboxProcessingDisposition.Processed, outcome.Disposition);
        Assert.True(gateway.Stored(message.Id).IsProcessed);
    }

    [Fact]
    public async Task StorageFailure_BacksOffInsteadOfSpinning()
    {
        var gateway = new FakeOutboxGateway
        {
            DequeueError = PersistenceErrors.UnavailableError("database down"),
        };
        var worker = CreateWorker(
            gateway,
            (_, _) => Task.FromResult(OutboxProcessingResult.Ok()),
            pollInterval: TimeSpan.FromMilliseconds(50));
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));

        await worker.RunAsync(stop.Token);

        Assert.InRange(gateway.DequeueCalls, 1, 20);
    }

    [Fact]
    public async Task SqliteEndToEnd_DrainsAndAcknowledges()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var first = TestData.Outbox(id: Guid.Parse("dddddddd-0000-0000-0000-000000000010"));
        var second = TestData.Outbox(
            id: Guid.Parse("dddddddd-0000-0000-0000-000000000011"),
            occurredAt: TestData.Created.AddSeconds(1));
        Assert.True((await store.Outbox.EnqueueAsync(first)).IsSuccess);
        Assert.True((await store.Outbox.EnqueueAsync(second)).IsSuccess);

        var seen = new List<Guid>();
        var worker = new OutboxWorker(
            EfOutboxProcessingGateway.For(PersistenceProvider.Sqlite, database.ConnectionString),
            (message, _) =>
            {
                seen.Add(message.Id);
                return Task.FromResult(OutboxProcessingResult.Ok());
            },
            new OutboxWorkerOptions
            {
                BatchSize = 1,
                PollInterval = TimeSpan.FromMilliseconds(5),
                BaseRetryDelay = TimeSpan.FromMilliseconds(1),
                MaxRetryDelay = TimeSpan.FromMilliseconds(5),
                FlushTimeout = WaitLimit,
            });

        var result = await worker.FlushAsync(WaitLimit);

        Assert.Equal(2, result.Processed);
        Assert.Equal([first.Id, second.Id], seen);

        await using var reloaded = database.CreateStore();
        var pending = await reloaded.Outbox.DequeueBatchAsync(10);
        Assert.Empty(pending.Value);
    }

    [Fact]
    public async Task SqliteEndToEnd_DeadLettersAPoisonMessage()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var message = TestData.Outbox();
        Assert.True((await store.Outbox.EnqueueAsync(message)).IsSuccess);

        var worker = new OutboxWorker(
            EfOutboxProcessingGateway.For(PersistenceProvider.Sqlite, database.ConnectionString),
            (_, _) => Task.FromResult(
                OutboxProcessingResult.Failure("permanently malformed", isRetryable: false)),
            new OutboxWorkerOptions
            {
                BatchSize = 4,
                PollInterval = TimeSpan.FromMilliseconds(5),
                BaseRetryDelay = TimeSpan.FromMilliseconds(1),
                MaxRetryDelay = TimeSpan.FromMilliseconds(5),
                FlushTimeout = WaitLimit,
            });

        var result = await worker.FlushAsync(WaitLimit);

        Assert.Equal(1, result.DeadLettered);

        await using var context = database.CreateContext();
        var row = await context.OutboxMessages.FindAsync(message.Id);
        Assert.NotNull(row);
        Assert.NotNull(row.DeadLetteredAt);
        Assert.Equal("permanently malformed", row.LastError);

        var pending = await store.Outbox.DequeueBatchAsync(10);
        Assert.Empty(pending.Value);
    }

    private static OutboxWorker CreateWorker(
        FakeOutboxGateway gateway,
        OutboxMessageProcessor processor,
        TimeSpan? baseRetryDelay = null,
        TimeSpan? pollInterval = null,
        Action<OutboxProcessingOutcome>? observer = null) =>
        new(
            gateway,
            processor,
            new OutboxWorkerOptions
            {
                BatchSize = 8,
                PollInterval = pollInterval ?? TimeSpan.FromMilliseconds(5),
                BaseRetryDelay = baseRetryDelay ?? TimeSpan.FromMilliseconds(1),
                MaxRetryDelay = baseRetryDelay ?? TimeSpan.FromMilliseconds(5),
                FlushTimeout = WaitLimit,
            },
            observer: observer);
}
