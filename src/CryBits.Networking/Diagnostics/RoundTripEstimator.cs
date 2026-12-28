namespace CryBits.Networking.Diagnostics;

/// <summary>
/// A deterministic, integer-only round-trip time estimator.
/// </summary>
/// <remarks>
/// The estimator is the classic two-coefficient filter: the smoothed round-trip time is
/// <c>(7 * rtt + sample) / 8</c> and the variation is <c>(3 * jitter + |rtt - sample|) / 4</c>. All
/// arithmetic is integer, so the estimate never depends on floating-point rounding or a clock.
/// </remarks>
internal struct RoundTripEstimator
{
    /// <summary>The smoothed round-trip time estimate in milliseconds.</summary>
    public int RoundTripMilliseconds { get; private set; }

    /// <summary>The smoothed round-trip variation in milliseconds.</summary>
    public int JitterMilliseconds { get; private set; }

    /// <summary>The number of samples observed so far.</summary>
    public int Samples { get; private set; }

    /// <summary>Feeds one round-trip sample into the filter.</summary>
    /// <param name="sampleMilliseconds">The observed round-trip time. Must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sampleMilliseconds"/> is negative.</exception>
    public void Observe(int sampleMilliseconds)
    {
        if (sampleMilliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampleMilliseconds),
                sampleMilliseconds,
                "A round-trip sample must not be negative."
            );
        }

        if (Samples == 0)
        {
            RoundTripMilliseconds = sampleMilliseconds;
            JitterMilliseconds = 0;
            Samples = 1;
            return;
        }

        var variation = Math.Abs(sampleMilliseconds - RoundTripMilliseconds);
        RoundTripMilliseconds = ((7 * RoundTripMilliseconds) + sampleMilliseconds) / 8;
        JitterMilliseconds = ((3 * JitterMilliseconds) + variation) / 4;
        Samples++;
    }
}
