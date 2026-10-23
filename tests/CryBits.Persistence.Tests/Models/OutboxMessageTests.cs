using CryBits.Persistence.Outbox;

namespace CryBits.Persistence.Tests.Models;

/// <summary>Verifies the outbox message lifecycle and attempt accounting.</summary>
public sealed class OutboxMessageTests
{
    /// <summary>A new message is pending and carries no attempts.</summary>
    [Fact]
    public void Construction_starts_pending()
    {
        var message = TestData.Outbox();

        Assert.False(message.IsProcessed);
        Assert.Null(message.ProcessedAt);
        Assert.Equal(0, message.Attempts);
        Assert.Equal("trade.committed", message.Type);
        Assert.Equal("{\"trade\":1}", message.PayloadJson);
        Assert.Equal(TestData.Created, message.OccurredAt);
    }

    /// <summary>Marking processed records the timestamp; a repeated acknowledgement is idempotent.</summary>
    [Fact]
    public void Mark_processed_is_idempotent()
    {
        var message = TestData.Outbox();

        var processed = message.MarkProcessed(TestData.Updated);
        var repeated = processed.MarkProcessed(TestData.Updated.AddMinutes(1));

        Assert.True(processed.IsProcessed);
        Assert.Equal(TestData.Updated, processed.ProcessedAt);
        Assert.Same(processed, repeated);
        Assert.False(message.IsProcessed);
        Assert.Null(message.ProcessedAt);
    }

    /// <summary>A failed attempt increments the count and leaves the message pending.</summary>
    [Fact]
    public void Failed_attempt_increments_and_stays_pending()
    {
        var message = TestData.Outbox();

        var failed = message.RecordFailedAttempt();
        var failedTwice = failed.RecordFailedAttempt();

        Assert.Equal(1, failed.Attempts);
        Assert.Equal(2, failedTwice.Attempts);
        Assert.False(failedTwice.IsProcessed);
        Assert.Equal(0, message.Attempts);
    }

    /// <summary>Negative attempts and blank fields are shape violations.</summary>
    [Fact]
    public void Invalid_shape_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            new OutboxMessage(Guid.Empty, "type", "{}", TestData.Created, null, 0));
        Assert.Throws<ArgumentException>(() => TestData.Outbox(type: " "));
        Assert.Throws<ArgumentException>(() => TestData.Outbox() with { PayloadJson = "" });
        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.Outbox() with { Attempts = -1 });
        Assert.Throws<ArgumentException>(() => TestData.Outbox() with { LastError = " " });
    }

    /// <summary>A failed attempt on a processed message is a programming error, never silent.</summary>
    [Fact]
    public void Record_failed_attempt_on_processed_message_throws()
    {
        var processed = TestData.Outbox().MarkProcessed(TestData.Updated);

        Assert.Throws<InvalidOperationException>(() => processed.RecordFailedAttempt());
        Assert.Throws<InvalidOperationException>(() => processed.RecordFailedAttempt(TestData.Updated));
        Assert.Equal(0, processed.Attempts);
    }

    /// <summary>Retry metadata is durable and poison state is terminal.</summary>
    [Fact]
    public void Retry_metadata_and_dead_letter_state_are_durable()
    {
        var message = TestData.Outbox();

        var retried = message.RecordFailedAttempt(
            TestData.Updated,
            TestData.Updated.AddMinutes(1),
            "broker offline");

        Assert.Equal(1, retried.Attempts);
        Assert.Equal(TestData.Updated.AddMinutes(1), retried.NextAttemptAt);
        Assert.Equal("broker offline", retried.LastError);
        Assert.False(retried.IsDeadLettered);

        var dead = retried;
        for (var attempt = 2; attempt <= OutboxMessage.MaxAttempts; attempt++)
        {
            dead = dead.RecordFailedAttempt(TestData.Updated, null, "still offline");
        }

        Assert.Equal(OutboxMessage.MaxAttempts, dead.Attempts);
        Assert.True(dead.IsDeadLettered);
        Assert.Equal(TestData.Updated, dead.DeadLetteredAt);
        Assert.Null(dead.NextAttemptAt);
        Assert.Throws<InvalidOperationException>(() => dead.RecordFailedAttempt(TestData.Updated));
    }
}
