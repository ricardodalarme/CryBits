using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Diagnostics;

/// <summary>
/// Mutable traffic counters for one transport session.
/// </summary>
/// <remarks>
/// The accumulator is an internal value type with private setters, so only the transport can advance
/// counters, and the public projection is the immutable <see cref="ConnectionMetrics"/>. It has no
/// public mutable fields. Counters advance in the order the transport loop observes traffic, so two
/// runs with the same virtual schedule produce the same values.
/// </remarks>
internal struct TransportMetricsAccumulator
{
    /// <summary>Payload bytes committed to the network.</summary>
    public long BytesSent { get; private set; }

    /// <summary>Payload bytes accepted from the network.</summary>
    public long BytesReceived { get; private set; }

    /// <summary>Packets handed to the network, including retransmissions and duplicates.</summary>
    public long PacketsSent { get; private set; }

    /// <summary>Packets accepted from the network.</summary>
    public long PacketsReceived { get; private set; }

    /// <summary>Packets that never reached the application.</summary>
    public long PacketsLost { get; private set; }

    /// <summary>Packets suppressed because they duplicated an already-delivered reliable message.</summary>
    public long PacketsDeduplicated { get; private set; }

    /// <summary>Snapshot payloads replaced by a newer snapshot before they were written.</summary>
    public long SnapshotsCoalesced { get; private set; }

    /// <summary>Records one packet handed to the network.</summary>
    /// <param name="bytes">The packet length in bytes.</param>
    public void AddSent(int bytes)
    {
        PacketsSent++;
        BytesSent += bytes;
    }

    /// <summary>Records one packet accepted from the network.</summary>
    /// <param name="bytes">The packet length in bytes.</param>
    public void AddReceived(int bytes)
    {
        PacketsReceived++;
        BytesReceived += bytes;
    }

    /// <summary>Records packets that were dropped before the application saw them.</summary>
    /// <param name="packets">The number of dropped packets.</param>
    public void AddLost(long packets = 1) => PacketsLost += packets;

    /// <summary>Records packets whose payload the application already received once.</summary>
    /// <param name="packets">The number of duplicate packets suppressed.</param>
    public void AddDeduplicated(long packets = 1) => PacketsDeduplicated += packets;

    /// <summary>Records snapshot payloads replaced by a newer snapshot before they were written.</summary>
    /// <param name="snapshots">The number of replaced snapshot payloads.</param>
    public void AddCoalescedSnapshot(long snapshots = 1) => SnapshotsCoalesced += snapshots;

    /// <summary>Projects the counters into an immutable snapshot.</summary>
    /// <param name="roundTripMilliseconds">The current smoothed round-trip estimate.</param>
    /// <param name="jitterMilliseconds">The current smoothed round-trip variation.</param>
    /// <param name="snapshotsCoalesced">
    /// Snapshot payloads replaced before they were written, when the session tracks that policy outside
    /// this accumulator.
    /// </param>
    /// <returns>The snapshot.</returns>
    public readonly ConnectionMetrics ToMetrics(
        int roundTripMilliseconds,
        int jitterMilliseconds,
        long snapshotsCoalesced = 0
    ) =>
        new(
            BytesSent,
            BytesReceived,
            PacketsSent,
            PacketsReceived,
            PacketsLost,
            roundTripMilliseconds,
            jitterMilliseconds,
            PacketsDeduplicated,
            SnapshotsCoalesced + snapshotsCoalesced
        );
}
