using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Channels;

/// <summary>
/// One received fragment together with the message metadata needed to reassemble it.
/// </summary>
/// <param name="Channel">The channel the fragment arrived on.</param>
/// <param name="Delivery">The delivery guarantee of its message.</param>
/// <param name="Sequence">The per-channel message sequence number.</param>
/// <param name="FragmentIndex">The zero-based fragment index.</param>
/// <param name="FragmentCount">The number of fragments that make up the message.</param>
/// <param name="TotalLength">The total payload length of the message.</param>
/// <param name="Payload">The buffer holding the fragment bytes.</param>
/// <param name="Offset">The offset of the fragment inside <paramref name="Payload"/>.</param>
/// <param name="Length">The number of bytes in the fragment.</param>
internal readonly record struct InboundFragment(
    ChannelKind Channel,
    DeliveryMode Delivery,
    uint Sequence,
    int FragmentIndex,
    int FragmentCount,
    int TotalLength,
    byte[] Payload,
    int Offset,
    int Length
);

/// <summary>
/// The result of handing one fragment to an inbound channel buffer.
/// </summary>
internal enum InboundAcceptResult
{
    /// <summary>The fragment completed a message and the message is ready for the application.</summary>
    Enqueued = 0,

    /// <summary>The fragment was stored, but its message is incomplete.</summary>
    Buffered = 1,

    /// <summary>The fragment was rejected by the channel's sequencing rules and counts as loss.</summary>
    Dropped = 2,

    /// <summary>The fragment duplicated a message the channel already delivered; it is not loss.</summary>
    Duplicate = 3,

    /// <summary>The fragment belongs to a message the sender abandoned; it is neither delivered nor loss.</summary>
    Discarded = 4,

    /// <summary>The fragment metadata was inconsistent or exceeded the reassembly limits.</summary>
    Malformed = 5,

    /// <summary>A reliable message could not be accepted; the session must close with a protocol error.</summary>
    ProtocolError = 6,
}
