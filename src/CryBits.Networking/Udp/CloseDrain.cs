namespace CryBits.Networking.Udp;

/// <summary>
/// Decides when a closing session stops waiting for its reliable messages: after a stretch without
/// progress, or after a total limit however much still moves.
/// </summary>
public sealed class CloseDrain
{
    private readonly TimeProvider _time;
    private readonly TimeSpan _idle;
    private readonly TimeSpan _limit;
    private readonly long _started;
    private long _advanced;
    private int _fewest = int.MaxValue;

    /// <summary>Starts both clocks.</summary>
    /// <param name="time">The clock that measures the wait.</param>
    /// <param name="idle">The longest wait without progress.</param>
    /// <param name="limit">The longest wait in total.</param>
    public CloseDrain(TimeProvider time, TimeSpan idle, TimeSpan limit)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
        _idle = idle;
        _limit = limit;
        _started = _advanced = time.GetTimestamp();
    }

    /// <summary>Call on each look at the queue. True when the close should stop waiting.</summary>
    /// <param name="outstanding">What is not yet delivered. Progress is a new lowest value.</param>
    public bool GivesUp(int outstanding)
    {
        if (outstanding < _fewest)
        {
            _fewest = outstanding;
            _advanced = _time.GetTimestamp();
        }

        return _time.GetElapsedTime(_advanced) >= _idle || _time.GetElapsedTime(_started) >= _limit;
    }
}
