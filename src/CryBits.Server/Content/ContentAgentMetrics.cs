using System.Diagnostics.Metrics;

namespace CryBits.Server.Content;

/// <summary>
/// The content agent's metrics.
/// </summary>
/// <remarks>
/// Metrics use <see cref="System.Diagnostics.Metrics"/> only. Activation counts are also exposed through
/// <see cref="ContentAgentHealth"/>, so a host that does not subscribe to a meter still reports the
/// same facts.
/// </remarks>
public sealed class ContentAgentMetrics : IDisposable
{
    /// <summary>The meter name operators subscribe to.</summary>
    public const string MeterName = "CryBits.Server.Content";

    private readonly Meter _meter;
    private readonly Counter<long> _activations;
    private readonly Counter<long> _failures;
    private readonly Counter<long> _ignoredChanges;
    private long _activationCount;
    private long _failureCount;
    private long _ignoredChangeCount;
    private int _disposed;

    /// <summary>Creates the metrics.</summary>
    public ContentAgentMetrics()
    {
        _meter = new Meter(MeterName);
        _activations = _meter.CreateCounter<long>("crybits.server.content.activations");
        _failures = _meter.CreateCounter<long>("crybits.server.content.failures");
        _ignoredChanges = _meter.CreateCounter<long>("crybits.server.content.changes.ignored");
    }

    /// <summary>Records a successful activation.</summary>
    public void Activated()
    {
        Interlocked.Increment(ref _activationCount);
        _activations.Add(1);
    }

    /// <summary>Records a failed activation attempt.</summary>
    /// <param name="code">The failure code.</param>
    public void Failed(ContentAgentFailureCode code)
    {
        Interlocked.Increment(ref _failureCount);
        _failures.Add(1, new KeyValuePair<string, object?>("code", code));
    }

    /// <summary>Records a watch event that does not affect the live revision.</summary>
    public void IgnoredChange()
    {
        Interlocked.Increment(ref _ignoredChangeCount);
        _ignoredChanges.Add(1);
    }

    /// <summary>The number of activations recorded since the process started.</summary>
    public long ActivationCount => Interlocked.Read(ref _activationCount);

    /// <summary>The number of failed activation attempts recorded since the process started.</summary>
    public long FailureCount => Interlocked.Read(ref _failureCount);

    /// <summary>The number of non-live watch events ignored since the process started.</summary>
    public long IgnoredChangeCount => Interlocked.Read(ref _ignoredChangeCount);

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _meter.Dispose();
        }
    }
}
