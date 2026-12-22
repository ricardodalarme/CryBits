using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Loopback;

/// <summary>
/// One packet committed to the virtual network.
/// </summary>
/// <remarks>
/// A payload larger than the MTU becomes several packets that share a sequence number and fragment
/// index. Packets are immutable once scheduled; fault injection creates new packets rather than
/// mutating scheduled ones.
/// </remarks>
internal sealed class LoopbackPacket
{
    /// <summary>The session that sent the packet.</summary>
    public required LoopbackLink Source { get; init; }

    /// <summary>The session the packet is addressed to.</summary>
    public required LoopbackLink Target { get; init; }

    /// <summary>The channel the packet belongs to.</summary>
    public required ChannelKind Channel { get; init; }

    /// <summary>The delivery guarantee of its message.</summary>
    public required DeliveryMode Delivery { get; init; }

    /// <summary>The per-channel message sequence number.</summary>
    public required uint Sequence { get; init; }

    /// <summary>The zero-based fragment index.</summary>
    public required int FragmentIndex { get; init; }

    /// <summary>The number of fragments in the message.</summary>
    public required int FragmentCount { get; init; }

    /// <summary>The total payload length of the message.</summary>
    public required int TotalLength { get; init; }

    /// <summary>The buffer holding the fragment bytes.</summary>
    public required byte[] Payload { get; init; }

    /// <summary>The offset of the fragment inside <see cref="Payload"/>.</summary>
    public required int Offset { get; init; }

    /// <summary>The number of bytes in the fragment.</summary>
    public required int Length { get; init; }

    /// <summary>The one-way delay applied to this packet, used for the round-trip estimate.</summary>
    public required long OneWayTicks { get; init; }

    /// <summary>The virtual time the packet becomes visible to the receiver.</summary>
    public required long DeliveryTicks { get; init; }

    /// <summary>The transmission ordinal, used as the deterministic tiebreaker for equal delivery times.</summary>
    public required ulong Ordinal { get; init; }
}
