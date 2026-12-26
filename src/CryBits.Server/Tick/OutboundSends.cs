using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Server.Observability;
using CryBits.Server.Replication;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Ticking;

/// <summary>
/// Watches the sends the tick starts and never waits for, and latches the ones that fail.
/// </summary>
internal sealed class OutboundSends
{
    private readonly ServerMetrics _metrics;
    private readonly ILogger _logger;
    private readonly Func<Tick> _lastTick;

    internal OutboundSends(
        ServerMetrics metrics,
        ILogger logger,
        Func<Tick> lastTick)
    {
        _metrics = metrics;
        _logger = logger;
        _lastTick = lastTick;
    }

    private int _fanOutFaultFlag;

    /// <summary>Takes the fault latched since the last call.</summary>
    public bool TakeFault() => Interlocked.Exchange(ref _fanOutFaultFlag, 0) != 0;

    /// <summary>Observes one framed emission without waiting for it.</summary>
    /// <param name="entry">The observer that owns the emitter.</param>
    /// <param name="send">The emission result: framed, or skipped because the subject is not visible.</param>
    /// <remarks>
    /// A send that already carries a failure is classified here, in the tick that produced it, exactly like a
    /// synchronously throwing transport. A send that is merely incomplete is observed later.
    /// </remarks>
    internal void SendEvent(ServerObserverReplication entry, ValueTask<bool> send)
    {
        if (send.IsCompletedSuccessfully)
        {
            RecordEmission(send.Result);
            return;
        }

        if (send.IsCanceled)
        {
            // The transport already reported cancellation: a closing session, not a fan-out fault.
            return;
        }

        if (send.IsFaulted)
        {
            // Reading Exception marks it observed; the tick must not let an unobserved task exception surface.
            Exception exception = send.AsTask().Exception!;

            if (IsCancellation(exception))
            {
                // A cancellation surfaced as a fault (a transport that completes with a faulted task carrying
                // an OperationCanceledException) is the same closing session, not a fan-out fault.
                return;
            }

            // The failure is already known in this tick, so it is classified here exactly like a
            // synchronously throwing transport: counted, logged at error level, and folded into the result of
            // the fan-out that is running.
            Interlocked.Exchange(ref _fanOutFaultFlag, 1);

            ReportEmissionFault(exception, entry.Session, entry.Zone, _lastTick());
            return;
        }

        _ = CompleteEmissionAsync(send, entry.Session, entry.Zone);
    }

    /// <summary>Counts and logs one failed emission.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="session">The session whose lane failed.</param>
    /// <param name="zone">The zone the fact belongs to.</param>
    /// <param name="tick">The tick the failure is attributed to.</param>
    internal void ReportEmissionFault(Exception exception, SessionId session, ZoneId zone, Tick tick)
    {
        _metrics.EventFanOutFault();
        _logger.LogError(
            exception,
            "Emitting the facts of zone {ZoneId} at tick {Tick} to session {SessionId} failed; the other observers still receive theirs and the tick keeps running.",
            zone,
            tick.Value,
            session);
    }

    /// <summary>Observes a send that did not complete synchronously.</summary>
    internal async Task ObserveAsync(Task task, SessionId session)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A cancelled send belongs to a closing session.
        }
        catch (TransportException exception) when (exception.TransportErrorValue.Code == TransportErrorCode.Unsupported)
        {
            _logger.LogWarning(
                exception,
                "A message for session {SessionId} cannot be sent on its connection; the client may be missing state.",
                session);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(
                exception,
                "Queueing outbound traffic for session {SessionId} failed; the next snapshot supersedes it.",
                session);
        }
    }

    /// <summary>Records one emission outcome.</summary>
    /// <param name="framed">Whether the emitter framed the fact.</param>
    private void RecordEmission(bool framed)
    {
        if (framed)
        {
            _metrics.EventsEmitted(1);
        }
        else
        {
            _metrics.EventsSkipped(1);
        }
    }

    /// <summary>Completes an emission that did not finish synchronously.</summary>
    /// <param name="send">The pending emission.</param>
    /// <param name="session">The session the fact was addressed to.</param>
    /// <param name="zone">The zone the fact belongs to.</param>
    /// <remarks>
    /// A failure that surfaces here is a fan-out fault of the same class as a synchronous one: it is counted,
    /// logged at error level, and latched so the next fan-out reports the tick as faulted. Cancellation is the
    /// closing session, not a fault. The tick that produced the fact has already returned, so this path can
    /// only attribute the fault to the next one.
    /// </remarks>
    private async Task CompleteEmissionAsync(ValueTask<bool> send, SessionId session, ZoneId zone)
    {
        try
        {
            RecordEmission(await send.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // A cancelled send belongs to a closing session.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException && !IsCancellation(exception))
        {
            Interlocked.Exchange(ref _fanOutFaultFlag, 1);
            ReportEmissionFault(exception, session, zone, _lastTick());
        }
    }

    /// <summary>Returns whether an emission failure is a cancellation rather than a fault.</summary>
    /// <param name="exception">The failure to classify.</param>
    /// <returns><see langword="true"/> when every cause is a cancellation.</returns>
    /// <remarks>
    /// An awaiting caller sees an <see cref="OperationCanceledException"/> directly, while reading a faulted
    /// task's <see cref="Task.Exception"/> yields the aggregate. Both are a closing session, not a fan-out
    /// fault, so the classification has to look through the aggregate.
    /// </remarks>
    private static bool IsCancellation(Exception exception) =>
        exception is OperationCanceledException
        || (exception is AggregateException aggregate
            && aggregate.InnerExceptions.Count > 0
            && aggregate.InnerExceptions.All(static inner => inner is OperationCanceledException));
}
