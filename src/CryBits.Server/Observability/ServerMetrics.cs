using System.Diagnostics.Metrics;

namespace CryBits.Server.Observability;

/// <summary>
/// The server's built-in metrics.
/// </summary>
/// <remarks>
/// <para>
/// Metrics use <see cref="System.Diagnostics.Metrics"/> only. Exporting them through OpenTelemetry is a
/// deployment concern: the host exposes a plain-text scrape endpoint and an operator wires OTLP outside
/// the engine. No exporter package is referenced here.
/// </para>
/// <para>
/// Every instrument also keeps a plain total, so the runtime status and a test can read the same numbers
/// without a meter listener.
/// </para>
/// </remarks>
public sealed class ServerMetrics : IDisposable
{
    /// <summary>The meter name operators subscribe to.</summary>
    public const string MeterName = "CryBits.Server";

    private readonly Meter _meter;
    private readonly Counter<long> _sessionsAccepted;
    private readonly Counter<long> _sessionsClosed;
    private readonly Counter<long> _protocolErrors;
    private readonly Counter<long> _snapshotsSent;
    private readonly Counter<long> _snapshotsDeferred;
    private readonly Counter<long> _snapshotsCoalesced;
    private readonly Counter<long> _snapshotsFailed;
    private readonly Counter<long> _commandsAccepted;
    private readonly Counter<long> _commandsRejected;
    private readonly Counter<long> _keyframeRequests;
    private readonly Counter<long> _keyframesServed;
    private readonly Counter<long> _keyframesDropped;
    private readonly Counter<long> _keyframesFailed;
    private readonly Counter<long> _aliasExhaustions;
    private readonly Counter<long> _persistenceFailures;
    private readonly Counter<long> _sessionFaults;
    private readonly Counter<long> _eventsConsumed;
    private readonly Counter<long> _eventsEmitted;
    private readonly Counter<long> _eventsSkipped;
    private readonly Counter<long> _eventsDropped;
    private readonly Counter<long> _eventFanOutFaults;
    private readonly UpDownCounter<long> _activeSessions;
    private long _protocolErrorCount;
    private long _persistenceFailureCount;
    private long _sessionFaultCount;
    private long _commandsAcceptedCount;
    private long _commandsRejectedCount;
    private long _snapshotsSentCount;
    private long _snapshotsDeferredCount;
    private long _snapshotsCoalescedCount;
    private long _snapshotsFailedCount;
    private long _keyframeRequestCount;
    private long _keyframeServedCount;
    private long _keyframeDroppedCount;
    private long _keyframeFailedCount;
    private long _aliasExhaustionCount;
    private long _eventsConsumedCount;
    private long _eventsEmittedCount;
    private long _eventsSkippedCount;
    private long _eventsDroppedCount;
    private long _eventFanOutFaultCount;
    private int _disposed;

    /// <summary>Creates the metrics.</summary>
    public ServerMetrics()
    {
        _meter = new Meter(MeterName);
        _sessionsAccepted = _meter.CreateCounter<long>("crybits.server.sessions.accepted");
        _sessionsClosed = _meter.CreateCounter<long>("crybits.server.sessions.closed");
        _protocolErrors = _meter.CreateCounter<long>("crybits.server.protocol.errors");
        _snapshotsSent = _meter.CreateCounter<long>("crybits.server.snapshots.sent");
        _snapshotsDeferred = _meter.CreateCounter<long>("crybits.server.snapshots.deferred");
        _snapshotsCoalesced = _meter.CreateCounter<long>("crybits.server.snapshots.coalesced");
        _snapshotsFailed = _meter.CreateCounter<long>("crybits.server.snapshots.failed");
        _commandsAccepted = _meter.CreateCounter<long>("crybits.server.commands.accepted");
        _commandsRejected = _meter.CreateCounter<long>("crybits.server.commands.rejected");
        _keyframeRequests = _meter.CreateCounter<long>("crybits.server.keyframes.requested");
        _keyframesServed = _meter.CreateCounter<long>("crybits.server.keyframes.served");
        _keyframesDropped = _meter.CreateCounter<long>("crybits.server.keyframes.dropped");
        _keyframesFailed = _meter.CreateCounter<long>("crybits.server.keyframes.failed");
        _aliasExhaustions = _meter.CreateCounter<long>("crybits.server.interest.alias_exhaustions");
        _persistenceFailures = _meter.CreateCounter<long>("crybits.server.persistence.failures");
        _sessionFaults = _meter.CreateCounter<long>("crybits.server.sessions.faulted");
        _eventsConsumed = _meter.CreateCounter<long>("crybits.server.events.consumed");
        _eventsEmitted = _meter.CreateCounter<long>("crybits.server.events.emitted");
        _eventsSkipped = _meter.CreateCounter<long>("crybits.server.events.skipped");
        _eventsDropped = _meter.CreateCounter<long>("crybits.server.events.dropped");
        _eventFanOutFaults = _meter.CreateCounter<long>("crybits.server.events.fanout_faults");
        _activeSessions = _meter.CreateUpDownCounter<long>("crybits.server.sessions.active");
    }

    /// <summary>Records an accepted session.</summary>
    public void SessionAccepted()
    {
        _sessionsAccepted.Add(1);
        _activeSessions.Add(1);
    }

    /// <summary>Records a closed session.</summary>
    public void SessionClosed()
    {
        _sessionsClosed.Add(1);
        _activeSessions.Add(-1);
    }

    /// <summary>Records a protocol error.</summary>
    /// <param name="code">The numeric rejection code.</param>
    public void ProtocolError(ushort code)
    {
        Interlocked.Increment(ref _protocolErrorCount);
        _protocolErrors.Add(1, new KeyValuePair<string, object?>("code", code));
    }

    /// <summary>Records sent snapshots.</summary>
    /// <param name="count">The number of snapshots.</param>
    public void SnapshotsSent(long count)
    {
        Interlocked.Add(ref _snapshotsSentCount, count);
        _snapshotsSent.Add(count);
    }

    /// <summary>Records entity records a bandwidth budget deferred.</summary>
    /// <param name="count">The number of deferred entity records.</param>
    public void SnapshotsDeferred(long count)
    {
        Interlocked.Add(ref _snapshotsDeferredCount, count);
        _snapshotsDeferred.Add(count);
    }

    /// <summary>Records a snapshot a slow client skipped instead of queued.</summary>
    public void SnapshotCoalesced()
    {
        Interlocked.Increment(ref _snapshotsCoalescedCount);
        _snapshotsCoalesced.Add(1);
    }

    /// <summary>Records a snapshot that could not be encoded.</summary>
    public void SnapshotFailed()
    {
        Interlocked.Increment(ref _snapshotsFailedCount);
        _snapshotsFailed.Add(1);
    }

    /// <summary>Records the commands one drain accepted.</summary>
    /// <param name="count">The accepted commands.</param>
    public void CommandsAccepted(long count)
    {
        if (count <= 0)
        {
            return;
        }

        Interlocked.Add(ref _commandsAcceptedCount, count);
        _commandsAccepted.Add(count);
    }

    /// <summary>Records the commands one drain rejected.</summary>
    /// <param name="count">The rejected commands.</param>
    public void CommandsRejected(long count)
    {
        if (count <= 0)
        {
            return;
        }

        Interlocked.Add(ref _commandsRejectedCount, count);
        _commandsRejected.Add(count);
    }

    /// <summary>Records one keyframe request.</summary>
    public void KeyframeRequested()
    {
        Interlocked.Increment(ref _keyframeRequestCount);
        _keyframeRequests.Add(1);
    }

    /// <summary>Records one answered keyframe request.</summary>
    public void KeyframeServed()
    {
        Interlocked.Increment(ref _keyframeServedCount);
        _keyframesServed.Add(1);
    }

    /// <summary>Records one keyframe request that named a zone the session already left.</summary>
    public void KeyframeDropped()
    {
        Interlocked.Increment(ref _keyframeDroppedCount);
        _keyframesDropped.Add(1);
    }

    /// <summary>Records one keyframe request the server could not answer.</summary>
    public void KeyframeFailed()
    {
        Interlocked.Increment(ref _keyframeFailedCount);
        _keyframesFailed.Add(1);
    }

    /// <summary>Records one observer whose lifetime alias budget is spent.</summary>
    public void AliasExhausted()
    {
        Interlocked.Increment(ref _aliasExhaustionCount);
        _aliasExhaustions.Add(1);
    }

    /// <summary>Records a persistence failure.</summary>
    public void PersistenceFailure()
    {
        Interlocked.Increment(ref _persistenceFailureCount);
        _persistenceFailures.Add(1);
    }

    /// <summary>The number of protocol errors recorded since the process started.</summary>
    public long ProtocolErrorCount => Interlocked.Read(ref _protocolErrorCount);

    /// <summary>The number of persistence failures recorded since the process started.</summary>
    public long PersistenceFailureCount => Interlocked.Read(ref _persistenceFailureCount);

    /// <summary>The number of commands accepted since the process started.</summary>
    public long CommandsAcceptedCount => Interlocked.Read(ref _commandsAcceptedCount);

    /// <summary>The number of commands rejected since the process started.</summary>
    public long CommandsRejectedCount => Interlocked.Read(ref _commandsRejectedCount);

    /// <summary>The number of snapshots queued since the process started.</summary>
    public long SnapshotsSentCount => Interlocked.Read(ref _snapshotsSentCount);

    /// <summary>The number of entity records deferred by a bandwidth budget since the process started.</summary>
    public long SnapshotsDeferredCount => Interlocked.Read(ref _snapshotsDeferredCount);

    /// <summary>The number of snapshots coalesced for a slow client since the process started.</summary>
    public long SnapshotsCoalescedCount => Interlocked.Read(ref _snapshotsCoalescedCount);

    /// <summary>The number of snapshots that failed to encode since the process started.</summary>
    public long SnapshotsFailedCount => Interlocked.Read(ref _snapshotsFailedCount);

    /// <summary>The number of keyframe requests received since the process started.</summary>
    public long KeyframeRequestCount => Interlocked.Read(ref _keyframeRequestCount);

    /// <summary>The number of keyframes served since the process started.</summary>
    public long KeyframeServedCount => Interlocked.Read(ref _keyframeServedCount);

    /// <summary>The number of keyframe requests dropped as stale since the process started.</summary>
    public long KeyframeDroppedCount => Interlocked.Read(ref _keyframeDroppedCount);

    /// <summary>The number of keyframe requests the server could not answer since the process started.</summary>
    public long KeyframeFailedCount => Interlocked.Read(ref _keyframeFailedCount);

    /// <summary>The number of alias-exhaustion observations since the process started.</summary>
    public long AliasExhaustionCount => Interlocked.Read(ref _aliasExhaustionCount);

    /// <summary>Records a per-session process-loop fault.</summary>
    public void SessionFault()
    {
        Interlocked.Increment(ref _sessionFaultCount);
        _sessionFaults.Add(1);
    }

    /// <summary>The number of per-session process-loop faults recorded since the process started.</summary>
    public long SessionFaultCount => Interlocked.Read(ref _sessionFaultCount);

    /// <summary>Records the facts one zone's fan-out drained from its whole-tick batch.</summary>
    /// <param name="count">The number of facts drained.</param>
    public void EventsConsumed(long count)
    {
        if (count <= 0)
        {
            return;
        }

        Interlocked.Add(ref _eventsConsumedCount, count);
        _eventsConsumed.Add(count);
    }

    /// <summary>Records event frames an observer's lane accepted.</summary>
    /// <param name="count">The number of emissions.</param>
    public void EventsEmitted(long count)
    {
        if (count <= 0)
        {
            return;
        }

        Interlocked.Add(ref _eventsEmittedCount, count);
        _eventsEmitted.Add(count);
    }

    /// <summary>Records facts an emitter skipped because the observer cannot resolve the subject.</summary>
    /// <param name="count">The number of skipped emissions.</param>
    /// <remarks>
    /// A skip is the area-of-interest rule working: an event naming an entity the observer has no alias for
    /// must not be encoded with a foreign alias (ADR-057). It is metered separately from a capacity drop,
    /// which is the batch refusing a fact before any observer sees it.
    /// </remarks>
    public void EventsSkipped(long count)
    {
        if (count <= 0)
        {
            return;
        }

        Interlocked.Add(ref _eventsSkippedCount, count);
        _eventsSkipped.Add(count);
    }

    /// <summary>Records the facts a tick batch's per-type capacity refused.</summary>
    /// <param name="count">The number of dropped facts.</param>
    public void EventsDropped(long count)
    {
        if (count <= 0)
        {
            return;
        }

        Interlocked.Add(ref _eventsDroppedCount, count);
        _eventsDropped.Add(count);
    }

    /// <summary>Records one observer whose event emission threw.</summary>
    public void EventFanOutFault()
    {
        Interlocked.Increment(ref _eventFanOutFaultCount);
        _eventFanOutFaults.Add(1);
    }

    /// <summary>The number of tick facts the fan-out drained since the process started.</summary>
    public long EventsConsumedCount => Interlocked.Read(ref _eventsConsumedCount);

    /// <summary>The number of event frames queued for a session since the process started.</summary>
    public long EventsEmittedCount => Interlocked.Read(ref _eventsEmittedCount);

    /// <summary>The number of facts skipped because the observer could not resolve the subject.</summary>
    public long EventsSkippedCount => Interlocked.Read(ref _eventsSkippedCount);

    /// <summary>The number of facts a tick batch's capacity refused since the process started.</summary>
    public long EventsDroppedCount => Interlocked.Read(ref _eventsDroppedCount);

    /// <summary>The number of observer emissions that threw since the process started.</summary>
    public long EventFanOutFaultCount => Interlocked.Read(ref _eventFanOutFaultCount);

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _meter.Dispose();
        }
    }
}
