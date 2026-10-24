namespace CryBits.Net.Abstractions;

/// <summary>
/// A snapshot of the traffic counters and round-trip estimates for one session.
/// </summary>
/// <param name="BytesSent">Payload bytes committed to the network.</param>
/// <param name="BytesReceived">Payload bytes accepted from the network.</param>
/// <param name="PacketsSent">
/// Messages handed to the network. The loopback transport counts protocol packets, including fragments;
/// QUIC counts framed messages, because it has no packet-level counters.
/// </param>
/// <param name="PacketsReceived">
/// Messages accepted from the network. The loopback transport counts protocol packets, including
/// fragments; QUIC counts framed messages.
/// </param>
/// <param name="PacketsLost">
/// Packets that never reached the application, including retransmission give-ups. QUIC reports
/// <c>0</c>: its loss recovery is internal and MsQuic exposes no statistics through
/// <see cref="System.Net.Quic"/>.
/// </param>
/// <param name="RoundTripMilliseconds">
/// The smoothed round-trip time estimate in milliseconds. QUIC reports <c>0</c> rather than
/// synthesizing a value from a local clock, because it exposes no public round-trip statistic.
/// </param>
/// <param name="JitterMilliseconds">
/// The smoothed round-trip variation in milliseconds. QUIC reports <c>0</c> for the same reason as
/// <paramref name="RoundTripMilliseconds"/>.
/// </param>
/// <param name="PacketsDeduplicated">
/// Packets discarded because they duplicated a message the receiver had already delivered. They are
/// deliberately not part of <paramref name="PacketsLost"/>: a duplicate proves the link works, while a
/// loss proves it does not.
/// </param>
/// <param name="SnapshotsCoalesced">
/// Snapshot payloads discarded because a newer snapshot replaced them before they were written. A
/// transport that sends snapshots over a reliable, ordered stream keeps only the newest pending
/// payload, so this counter measures the backlog that policy avoided.
/// </param>
public readonly record struct ConnectionMetrics(
    long BytesSent,
    long BytesReceived,
    long PacketsSent,
    long PacketsReceived,
    long PacketsLost,
    int RoundTripMilliseconds,
    int JitterMilliseconds,
    long PacketsDeduplicated = 0,
    long SnapshotsCoalesced = 0);
