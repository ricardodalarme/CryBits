namespace CryBits.Networking.Channels;

/// <summary>
/// What a channel does when its bounded send queue is full.
/// </summary>
public enum BackpressurePolicy
{
    /// <summary>The send waits for a free slot. The returned task completes when the payload is queued.</summary>
    Await = 0,

    /// <summary>
    /// The send fails immediately with <see cref="Abstractions.TransportErrorCode.Backpressure"/> so the
    /// caller can shed load instead of stalling.
    /// </summary>
    Reject = 1,
}
