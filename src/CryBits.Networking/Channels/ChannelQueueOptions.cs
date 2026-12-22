namespace CryBits.Networking.Channels;

/// <summary>
/// The bounded-queue settings for one channel.
/// </summary>
/// <remarks>
/// The capacity is expressed in messages and doubles as the receive window the peer is allowed to fill,
/// so a session can never buffer more than <see cref="Capacity"/> payloads per channel in either
/// direction.
/// </remarks>
public readonly record struct ChannelQueueOptions(int Capacity, BackpressurePolicy Backpressure)
{
    /// <summary>The settings a channel uses when nothing else is requested: 32 messages, awaiting sends.</summary>
    public static ChannelQueueOptions Default => new(32, BackpressurePolicy.Await);
}
