using System.Diagnostics.Metrics;

namespace CryBits.Server.Observability;

/// <summary>
/// The server's built-in metrics.
/// </summary>
/// <remarks>
/// Metrics use <see cref="System.Diagnostics.Metrics"/> only. Exporting them through OpenTelemetry is a
/// deployment concern: the host exposes a plain-text scrape endpoint and an operator wires OTLP outside
/// the engine. No exporter package is referenced here.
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
    private readonly Counter<long> _persistenceFailures;
    private readonly Counter<long> _sessionFaults;
    private readonly UpDownCounter<long> _activeSessions;
    private long _protocolErrorCount;
    private long _persistenceFailureCount;
    private long _sessionFaultCount;
    private int _disposed;

    /// <summary>Creates the metrics.</summary>
    public ServerMetrics()
    {
        _meter = new Meter(MeterName);
        _sessionsAccepted = _meter.CreateCounter<long>("crybits.server.sessions.accepted");
        _sessionsClosed = _meter.CreateCounter<long>("crybits.server.sessions.closed");
        _protocolErrors = _meter.CreateCounter<long>("crybits.server.protocol.errors");
        _snapshotsSent = _meter.CreateCounter<long>("crybits.server.snapshots.sent");
        _persistenceFailures = _meter.CreateCounter<long>("crybits.server.persistence.failures");
        _sessionFaults = _meter.CreateCounter<long>("crybits.server.sessions.faulted");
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
    public void SnapshotsSent(long count) => _snapshotsSent.Add(count);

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

    /// <summary>Records a per-session process-loop fault.</summary>
    public void SessionFault()
    {
        Interlocked.Increment(ref _sessionFaultCount);
        _sessionFaults.Add(1);
    }

    /// <summary>The number of per-session process-loop faults recorded since the process started.</summary>
    public long SessionFaultCount => Interlocked.Read(ref _sessionFaultCount);

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _meter.Dispose();
        }
    }
}
