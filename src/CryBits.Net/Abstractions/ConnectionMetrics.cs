namespace CryBits.Net.Abstractions;

/// <summary>
/// A snapshot of the traffic counters and round-trip estimates for one session.
/// </summary>
/// <param name="BytesSent">Payload bytes committed to the network.</param>
/// <param name="BytesReceived">Payload bytes accepted from the network.</param>
/// <param name="PacketsSent">Packets handed to the network, including retransmissions and duplicates.</param>
/// <param name="PacketsReceived">Packets accepted from the network.</param>
/// <param name="PacketsLost">Packets that never reached the application, including retransmission give-ups.</param>
/// <param name="RoundTripMilliseconds">The smoothed round-trip time estimate in milliseconds.</param>
/// <param name="JitterMilliseconds">The smoothed round-trip variation in milliseconds.</param>
/// <param name="PacketsDeduplicated">
/// Packets discarded because they duplicated a message the receiver had already delivered. They are
/// deliberately not part of <paramref name="PacketsLost"/>: a duplicate proves the link works, while a
/// loss proves it does not.
/// </param>
public readonly record struct ConnectionMetrics(
    long BytesSent,
    long BytesReceived,
    long PacketsSent,
    long PacketsReceived,
    long PacketsLost,
    int RoundTripMilliseconds,
    int JitterMilliseconds,
    long PacketsDeduplicated = 0);
