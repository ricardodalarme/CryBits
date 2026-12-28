using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Diagnostics;

/// <summary>
/// What happened to one packet.
/// </summary>
public enum TransportTraceEvent
{
    /// <summary>The packet was committed to the virtual network and given a delivery time.</summary>
    Scheduled = 0,

    /// <summary>The packet reached the peer and was handed to its channel buffer.</summary>
    Delivered = 1,

    /// <summary>The packet was discarded, either by fault injection, sequencing, or a closed session.</summary>
    Dropped = 2,

    /// <summary>A reliable packet was rescheduled after a send attempt failed.</summary>
    Retransmitted = 3,

    /// <summary>A packet was duplicated by fault injection; the copy gets its own <see cref="Scheduled"/> event.</summary>
    Duplicated = 4,

    /// <summary>The session closed.</summary>
    Closed = 5,

    /// <summary>The receiver recognized a duplicate copy of an already-delivered message; it is not loss.</summary>
    SuppressedDuplicate = 6,

    /// <summary>A fragment failed validation or exceeded the reassembly limits, so its whole message was dropped.</summary>
    Malformed = 7,

    /// <summary>A fragment belonged to a message the sender had already abandoned, so it was ignored.</summary>
    Discarded = 8,
}

/// <summary>
/// One entry in a transport delivery trace.
/// </summary>
/// <param name="Time">The virtual time of the event.</param>
/// <param name="Session">The session the packet belongs to.</param>
/// <param name="Channel">The channel the packet belongs to.</param>
/// <param name="Sequence">The per-channel message sequence number.</param>
/// <param name="FragmentIndex">The zero-based fragment index.</param>
/// <param name="FragmentCount">The number of fragments in the message.</param>
/// <param name="Bytes">The packet length in bytes.</param>
/// <param name="Event">What happened.</param>
public readonly record struct TransportTraceEntry(
    TimeSpan Time,
    SessionId Session,
    ChannelKind Channel,
    uint Sequence,
    int FragmentIndex,
    int FragmentCount,
    int Bytes,
    TransportTraceEvent Event
);
