using CryBits.Core.Results;
using CryBits.Persistence.Outbox;

namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// Drains the transactional outbox with a bounded retry policy and dead-lettering.
/// </summary>
/// <remarks>
/// <para>
/// The worker polls batches of due messages, invokes the processor once per message, and records the
/// outcome. It is idempotent by message identity: a message another drain already acknowledged is treated
/// as handled, never as an error, so a restart or a second worker cannot double-apply a side effect that
/// the consumer made idempotent.
/// </para>
/// <para>
/// A retryable failure advances the attempt count and schedules the next attempt with exponential backoff
/// capped by <see cref="OutboxWorkerOptions.MaxRetryDelay"/>. At
/// <see cref="OutboxMessage.MaxAttempts"/> the message is dead-lettered and kept for inspection. A
/// non-retryable failure is dead-lettered immediately.
/// </para>
/// <para>
/// A storage failure (a dequeue that cannot reach the database) is treated as an empty poll: the loop
/// waits <see cref="OutboxWorkerOptions.PollInterval"/> before retrying, so an unavailable database never
/// turns the worker into a busy loop.
/// </para>
/// </remarks>
public sealed class OutboxWorker
{
    private readonly IOutboxProcessingGateway _gateway;
    private readonly OutboxMessageProcessor _processor;
    private readonly OutboxWorkerOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Action<OutboxProcessingOutcome>? _observer;
    private int _isRunning;

    /// <summary>Creates the worker.</summary>
    /// <param name="gateway">The durable seam the worker drains through.</param>
    /// <param name="processor">The side effect to apply per message.</param>
    /// <param name="options">The tuning, or <see langword="null"/> for the production defaults.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="observer">An optional sink for per-message outcomes.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The options are out of range.</exception>
    public OutboxWorker(
        IOutboxProcessingGateway gateway,
        OutboxMessageProcessor processor,
        OutboxWorkerOptions? options = null,
        TimeProvider? timeProvider = null,
        Action<OutboxProcessingOutcome>? observer = null)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(processor);
        _gateway = gateway;
        _processor = processor;
        _options = options ?? new OutboxWorkerOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _observer = observer;

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.BatchSize);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.PollInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.BaseRetryDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaxRetryDelay, _options.BaseRetryDelay);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.FlushTimeout, TimeSpan.Zero);
    }

    /// <summary>Polls and drains until the token is cancelled.</summary>
    /// <param name="cancellationToken">Stops the worker.</param>
    /// <returns>A task that completes when the loop exits.</returns>
    /// <exception cref="InvalidOperationException">The worker is already running.</exception>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _isRunning, 1) != 0)
        {
            throw new InvalidOperationException("The outbox worker is already running.");
        }

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var drained = await DrainOnceAsync(_options.BatchSize, cancellationToken)
                    .ConfigureAwait(false);
                if (drained.Total > 0 && drained.Failed == 0)
                {
                    continue;
                }

                try
                {
                    // An empty batch or a storage failure both back off. Spinning on a failing dequeue
                    // would burn a core while the database is unreachable.
                    await Task.Delay(_options.PollInterval, _timeProvider, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _isRunning, 0);
        }
    }

    /// <summary>Drains every currently due message, then returns.</summary>
    /// <param name="timeout">The deadline, or <see langword="null"/> for the configured flush timeout.</param>
    /// <param name="cancellationToken">Cancels the drain.</param>
    /// <returns>The accumulated drain result.</returns>
    /// <remarks>
    /// This is the shutdown and test entry point: it stops when a batch comes back empty, so newly
    /// scheduled retries are left for the next drain rather than spun on.
    /// </remarks>
    public async Task<OutboxDrainResult> FlushAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var limit = timeout ?? _options.FlushTimeout;
        var deadline = _timeProvider.GetUtcNow() + limit;

        var processed = 0;
        var retried = 0;
        var deadLettered = 0;
        var failed = 0;

        while (true)
        {
            if (_timeProvider.GetUtcNow() >= deadline)
            {
                return new OutboxDrainResult(processed, retried, deadLettered, failed, TimedOut: true);
            }

            var batch = await DrainOnceAsync(_options.BatchSize, cancellationToken)
                .ConfigureAwait(false);
            processed += batch.Processed;
            retried += batch.Retried;
            deadLettered += batch.DeadLettered;
            failed += batch.Failed;

            if (batch.Total == 0)
            {
                return new OutboxDrainResult(processed, retried, deadLettered, failed, TimedOut: false);
            }

            if (batch.Failed > 0)
            {
                // A storage failure would otherwise spin for the whole flush deadline.
                var remaining = deadline - _timeProvider.GetUtcNow();
                if (remaining <= TimeSpan.Zero)
                {
                    return new OutboxDrainResult(processed, retried, deadLettered, failed, TimedOut: true);
                }

                var wait = remaining < _options.PollInterval ? remaining : _options.PollInterval;
                try
                {
                    await Task.Delay(wait, _timeProvider, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return new OutboxDrainResult(processed, retried, deadLettered, failed, TimedOut: true);
                }
            }
        }
    }

    /// <summary>Drains at most one batch of due messages.</summary>
    /// <param name="maxCount">The maximum batch size, or <see langword="null"/> for the configured size.</param>
    /// <param name="cancellationToken">Cancels the drain.</param>
    /// <returns>The batch result.</returns>
    public async Task<OutboxDrainResult> DrainOnceAsync(
        int? maxCount,
        CancellationToken cancellationToken)
    {
        var size = maxCount ?? _options.BatchSize;
        var dequeued = await _gateway
            .DequeueBatchAsync(size, cancellationToken)
            .ConfigureAwait(false);

        if (dequeued.IsFailure)
        {
            return new OutboxDrainResult(0, 0, 0, 1, TimedOut: false);
        }

        var processed = 0;
        var retried = 0;
        var deadLettered = 0;
        var failed = 0;

        foreach (var message in dequeued.Value)
        {
            var outcome = await ProcessAsync(message, cancellationToken).ConfigureAwait(false);
            switch (outcome.Disposition)
            {
                case OutboxProcessingDisposition.Processed:
                case OutboxProcessingDisposition.AlreadyProcessed:
                    processed++;
                    break;
                case OutboxProcessingDisposition.Retried:
                    retried++;
                    break;
                case OutboxProcessingDisposition.DeadLettered:
                    deadLettered++;
                    break;
                default:
                    failed++;
                    break;
            }

            _observer?.Invoke(outcome);
        }

        return new OutboxDrainResult(processed, retried, deadLettered, failed, TimedOut: false);
    }

    private async Task<OutboxProcessingOutcome> ProcessAsync(
        OutboxMessage message,
        CancellationToken cancellationToken)
    {
        OutboxProcessingResult result;
        try
        {
            result = await _processor(message, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            result = OutboxProcessingResult.Failure(exception.Message);
        }

        var now = _timeProvider.GetUtcNow();
        if (result.IsSuccess)
        {
            return await AcknowledgeAsync(message, now, cancellationToken).ConfigureAwait(false);
        }

        if (!result.IsRetryable)
        {
            var poisoned = await _gateway
                .DeadLetterAsync(message.Id, now, result.Error!, cancellationToken)
                .ConfigureAwait(false);

            return poisoned.IsSuccess
                ? new OutboxProcessingOutcome(
                    message.Id,
                    OutboxProcessingDisposition.DeadLettered,
                    message.Attempts + 1,
                    result.Error)
                : new OutboxProcessingOutcome(
                    message.Id,
                    OutboxProcessingDisposition.Failed,
                    message.Attempts,
                    poisoned.Error.Message);
        }

        var nextAttemptAt = now + Backoff(message.Attempts);
        var failedAck = await _gateway
            .MarkFailedAsync(message.Id, now, result.Error, nextAttemptAt, cancellationToken)
            .ConfigureAwait(false);

        if (failedAck.IsFailure)
        {
            return new OutboxProcessingOutcome(
                message.Id,
                OutboxProcessingDisposition.Failed,
                message.Attempts,
                failedAck.Error.Message);
        }

        var attempts = message.Attempts + 1;
        return attempts >= OutboxMessage.MaxAttempts
            ? new OutboxProcessingOutcome(
                message.Id,
                OutboxProcessingDisposition.DeadLettered,
                attempts,
                result.Error)
            : new OutboxProcessingOutcome(
                message.Id,
                OutboxProcessingDisposition.Retried,
                attempts,
                result.Error);
    }

    private async Task<OutboxProcessingOutcome> AcknowledgeAsync(
        OutboxMessage message,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken)
    {
        var ack = await _gateway
            .MarkProcessedAsync(message.Id, processedAt, cancellationToken)
            .ConfigureAwait(false);

        if (ack.IsSuccess)
        {
            return new OutboxProcessingOutcome(
                message.Id,
                OutboxProcessingDisposition.Processed,
                message.Attempts,
                null);
        }

        return ack.Error.Code == PersistenceErrors.InvalidState
            ? new OutboxProcessingOutcome(
                message.Id,
                OutboxProcessingDisposition.AlreadyProcessed,
                message.Attempts,
                null)
            : new OutboxProcessingOutcome(
                message.Id,
                OutboxProcessingDisposition.Failed,
                message.Attempts,
                ack.Error.Message);
    }

    private TimeSpan Backoff(int attempts)
    {
        var ticks = _options.BaseRetryDelay.Ticks;
        for (var attempt = 0; attempt < attempts && ticks < _options.MaxRetryDelay.Ticks; attempt++)
        {
            ticks *= 2;
        }

        return TimeSpan.FromTicks(Math.Min(ticks, _options.MaxRetryDelay.Ticks));
    }
}
