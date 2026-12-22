using CryBits.Networking.Channels;

namespace CryBits.Networking.Udp;

/// <summary>
/// Settings shared by the UDP listener and client. The defaults suit a game session.
/// </summary>
public sealed record UdpTransportOptions
{
    /// <summary>
    /// How many reliable messages one channel may have unacknowledged, and what a send does when
    /// that many are waiting.
    /// </summary>
    public ChannelQueueOptions SendQueue { get; init; } = new(256, BackpressurePolicy.Await);

    /// <summary>
    /// How many received messages a session holds for the application. A full queue drops unreliable
    /// messages and closes the session on a reliable one.
    /// </summary>
    public int InboundCapacity { get; init; } = 4096;

    /// <summary>How many sessions a listener accepts at once.</summary>
    public int MaxSessions { get; init; } = 256;

    /// <summary>
    /// Rejects connections from programs that are not this game. It is not authentication and not a secret.
    /// </summary>
    public string ProtocolKey { get; init; } = "CryBits";

    /// <summary>
    /// How long a close waits without progress on unacknowledged reliable messages before it gives
    /// up. A large message that keeps moving is waited for, up to <see cref="CloseDrainLimit"/>.
    /// </summary>
    public TimeSpan CloseDrainTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest a close waits in total, so a peer that only trickles cannot hold a session.</summary>
    public TimeSpan CloseDrainLimit { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long a silent peer stays connected.</summary>
    public TimeSpan DisconnectTimeout { get; init; } = TimeSpan.FromSeconds(5);
}
