namespace CryBits.Networking.Security;

/// <summary>A monotonic millisecond timestamp from the framework time provider.</summary>
internal static class MonotonicClock
{
    /// <summary>The current monotonic time in milliseconds.</summary>
    public static long NowMilliseconds()
    {
        var provider = TimeProvider.System;
        var frequency = provider.TimestampFrequency;
        var perMillisecond = frequency >= 1000 ? frequency / 1000 : 1;
        return provider.GetTimestamp() / perMillisecond;
    }
}
