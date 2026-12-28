namespace CryBits.Client.Input;

/// <summary>Turns frame time into fixed input ticks.</summary>
/// <remarks>
/// MovementState is sampled once per server tick, not once per drawn frame. A hitch drops the missed ticks
/// instead of sending a burst, because the server applies at most one input per tick and a burst would
/// make prediction replay moves the server never made. Time is supplied by the caller, so a test can
/// drive it without sleeping.
/// </remarks>
public sealed class InputTickClock
{
    private readonly double _stepSeconds;
    private double _pendingSeconds;

    /// <summary>Creates a clock at a fixed tick rate.</summary>
    /// <param name="ticksPerSecond">The input ticks per second; must be positive and finite.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ticksPerSecond"/> is not positive.</exception>
    public InputTickClock(double ticksPerSecond = 30)
    {
        if (!double.IsFinite(ticksPerSecond) || ticksPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ticksPerSecond),
                ticksPerSecond,
                "The tick rate must be positive."
            );
        }

        _stepSeconds = 1.0 / ticksPerSecond;
    }

    /// <summary>Advances by one frame's elapsed time.</summary>
    /// <param name="seconds">The frame time in seconds; must not be negative.</param>
    /// <returns><see langword="true"/> when one input tick is due now.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative.</exception>
    public bool Advance(double seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);

        _pendingSeconds += seconds;
        if (_pendingSeconds < _stepSeconds)
        {
            return false;
        }

        _pendingSeconds = 0;
        return true;
    }

    /// <summary>Drops the accumulated time, for a screen change or a pause.</summary>
    public void Reset() => _pendingSeconds = 0;
}
