using System.Diagnostics.Metrics;
using CryBits.Server.Observability;

namespace CryBits.Server.Persistence;

/// <summary>
/// The tick-persistence metrics.
/// </summary>
/// <remarks>
/// The recorder joins the <c>CryBits.Server</c> meter. It counts what the tick boundary did — enqueue,
/// debounce, reject, flush — and never what the database did; the worker owns its own success and failure
/// counters.
/// </remarks>
public sealed class PersistenceMetrics : IDisposable
{
    private readonly Meter _meter;
    private readonly Counter<long> _enqueued;
    private readonly Counter<long> _rejected;
    private readonly Counter<long> _projectionFailures;
    private readonly Counter<long> _flushes;
    private readonly Counter<long> _failedFlushes;
    private readonly UpDownCounter<long> _queued;
    private long _enqueuedCount;
    private long _rejectedCount;
    private long _projectionFailureCount;
    private long _flushCount;
    private long _failedFlushCount;
    private int _disposed;

    /// <summary>Creates the recorder.</summary>
    public PersistenceMetrics()
    {
        _meter = new Meter(ServerMetrics.MeterName);
        _enqueued = _meter.CreateCounter<long>("crybits.server.persistence.saves.enqueued");
        _rejected = _meter.CreateCounter<long>("crybits.server.persistence.saves.rejected");
        _projectionFailures = _meter.CreateCounter<long>("crybits.server.persistence.saves.projection_failed");
        _flushes = _meter.CreateCounter<long>("crybits.server.persistence.flushes");
        _failedFlushes = _meter.CreateCounter<long>("crybits.server.persistence.flushes.failed");
        _queued = _meter.CreateUpDownCounter<long>("crybits.server.persistence.queue.depth");
    }

    /// <summary>The number of snapshots handed to the worker since startup.</summary>
    public long EnqueuedCount => Interlocked.Read(ref _enqueuedCount);

    /// <summary>The number of snapshots the boundary refused or could not project since startup.</summary>
    public long RejectedCount => Interlocked.Read(ref _rejectedCount);

    /// <summary>The number of snapshots that failed to project onto a durable record since startup.</summary>
    public long ProjectionFailureCount => Interlocked.Read(ref _projectionFailureCount);

    /// <summary>The number of shutdown flushes since startup.</summary>
    public long FlushCount => Interlocked.Read(ref _flushCount);

    /// <summary>The number of flushes that did not complete since startup.</summary>
    public long FailedFlushCount => Interlocked.Read(ref _failedFlushCount);

    /// <summary>The number of snapshots waiting in the tick queue.</summary>
    public long QueuedCount { get; private set; }

    /// <summary>Records one snapshot handed to the worker.</summary>
    public void Enqueued()
    {
        Interlocked.Increment(ref _enqueuedCount);
        _enqueued.Add(1);
    }

    /// <summary>Records one refused or unprojectable snapshot.</summary>
    public void Rejected()
    {
        Interlocked.Increment(ref _rejectedCount);
        _rejected.Add(1);
    }

    /// <summary>Records one snapshot that could not be projected onto a durable record.</summary>
    public void ProjectionFailed()
    {
        Interlocked.Increment(ref _projectionFailureCount);
        _projectionFailures.Add(1);
        Interlocked.Increment(ref _rejectedCount);
        _rejected.Add(1);
    }

    /// <summary>Records one shutdown flush.</summary>
    /// <param name="succeeded">Whether every queued snapshot was written before the deadline.</param>
    public void Flushed(bool succeeded)
    {
        Interlocked.Increment(ref _flushCount);
        _flushes.Add(1);

        if (succeeded)
        {
            return;
        }

        Interlocked.Increment(ref _failedFlushCount);
        _failedFlushes.Add(1);
    }

    /// <summary>Records the tick queue depth.</summary>
    /// <param name="depth">The number of pending snapshots.</param>
    public void RecordQueueDepth(int depth)
    {
        if (depth < 0)
        {
            return;
        }

        var delta = depth - QueuedCount;
        QueuedCount = depth;

        if (delta != 0)
        {
            _queued.Add(delta);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _meter.Dispose();
        }
    }
}
