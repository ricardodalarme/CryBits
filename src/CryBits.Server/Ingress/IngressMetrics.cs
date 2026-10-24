using System.Diagnostics.Metrics;
using CryBits.Server.Observability;

namespace CryBits.Server.Ingress;

/// <summary>
/// The command-ingress metrics.
/// </summary>
/// <remarks>
/// The recorder joins the <c>CryBits.Server</c> meter and keeps plain counters alongside the instruments,
/// so an operator sees ingress health next to sessions and ticks while a test asserts the counters
/// directly. Rejections are attributed to the stable
/// <see cref="CryBits.Simulation.Contracts.Commands.CommandRejectionReason"/> value, never to a formatted
/// message.
/// </remarks>
public sealed class IngressMetrics : IDisposable
{
    private readonly Meter _meter;
    private readonly Counter<long> _accepted;
    private readonly Counter<long> _rejected;
    private readonly Counter<long> _decodeFailures;
    private readonly Counter<long> _closedSessions;
    private readonly Counter<long> _unknownSessions;
    private readonly UpDownCounter<long> _backlog;
    private readonly long[] _rejectedByReason;
    private long _acceptedCount;
    private long _rejectedCount;
    private long _decodeFailureCount;
    private long _closedSessionCount;
    private long _unknownSessionCount;
    private int _disposed;

    /// <summary>Creates the recorder.</summary>
    public IngressMetrics()
    {
        _meter = new Meter(ServerMetrics.MeterName);
        _accepted = _meter.CreateCounter<long>("crybits.server.ingress.commands.accepted");
        _rejected = _meter.CreateCounter<long>("crybits.server.ingress.commands.rejected");
        _decodeFailures = _meter.CreateCounter<long>("crybits.server.ingress.decode.failures");
        _closedSessions = _meter.CreateCounter<long>("crybits.server.ingress.sessions.closed");
        _unknownSessions = _meter.CreateCounter<long>("crybits.server.ingress.sessions.unknown");
        _backlog = _meter.CreateUpDownCounter<long>("crybits.server.ingress.backlog");
        _rejectedByReason = new long[Enum.GetValues<CryBits.Simulation.Contracts.Commands.CommandRejectionReason>().Length];
    }

    /// <summary>The number of commands accepted since startup.</summary>
    public long AcceptedCount => Interlocked.Read(ref _acceptedCount);

    /// <summary>The number of commands rejected since startup.</summary>
    public long RejectedCount => Interlocked.Read(ref _rejectedCount);

    /// <summary>The number of frames that failed to decode since startup.</summary>
    public long DecodeFailureCount => Interlocked.Read(ref _decodeFailureCount);

    /// <summary>The number of sessions closed as overloaded or invalid since startup.</summary>
    public long ClosedSessionCount => Interlocked.Read(ref _closedSessionCount);

    /// <summary>The number of commands dropped because their session was already gone.</summary>
    public long UnknownSessionCount => Interlocked.Read(ref _unknownSessionCount);

    /// <summary>The number of commands waiting for ingress after the last drain.</summary>
    public long Backlog { get; private set; }

    /// <summary>Reads the rejection count of one stable reason.</summary>
    /// <param name="reason">The rejection reason.</param>
    /// <returns>The number of rejections attributed to the reason since startup.</returns>
    public long RejectedByReason(CryBits.Simulation.Contracts.Commands.CommandRejectionReason reason)
    {
        var index = (int)reason;
        return (uint)index < (uint)_rejectedByReason.Length
            ? Interlocked.Read(ref _rejectedByReason[index])
            : 0;
    }

    /// <summary>Records one accepted command.</summary>
    public void Accepted()
    {
        Interlocked.Increment(ref _acceptedCount);
        _accepted.Add(1);
    }

    /// <summary>Records one rejected command.</summary>
    /// <param name="reason">The stable rejection reason.</param>
    public void Rejected(CryBits.Simulation.Contracts.Commands.CommandRejectionReason reason)
    {
        Interlocked.Increment(ref _rejectedCount);
        _rejected.Add(1, new KeyValuePair<string, object?>("reason", (int)reason));

        var index = (int)reason;
        if ((uint)index < (uint)_rejectedByReason.Length)
        {
            Interlocked.Increment(ref _rejectedByReason[index]);
        }
    }

    /// <summary>Records one frame that could not be decoded.</summary>
    public void DecodeFailed()
    {
        Interlocked.Increment(ref _decodeFailureCount);
        _decodeFailures.Add(1);
    }

    /// <summary>Records a session closed by ingress.</summary>
    public void SessionClosed()
    {
        Interlocked.Increment(ref _closedSessionCount);
        _closedSessions.Add(1);
    }

    /// <summary>Records a command whose session was no longer live.</summary>
    public void UnknownSession()
    {
        Interlocked.Increment(ref _unknownSessionCount);
        _unknownSessions.Add(1);
    }

    /// <summary>Records the queue depth observed after a drain.</summary>
    /// <param name="backlog">The number of commands still queued.</param>
    public void RecordBacklog(int backlog)
    {
        if (backlog < 0)
        {
            return;
        }

        var delta = backlog - Backlog;
        Backlog = backlog;

        if (delta != 0)
        {
            _backlog.Add(delta);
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
