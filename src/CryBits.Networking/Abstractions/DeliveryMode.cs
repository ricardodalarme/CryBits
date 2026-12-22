namespace CryBits.Networking.Abstractions;

/// <summary>
/// The delivery guarantee applied to a payload on its channel.
/// </summary>
/// <remarks>
/// <para>
/// A channel is bound to the delivery mode of its first accepted payload for the lifetime of the
/// session. A later send that requests a different mode on the same channel is rejected with
/// <see cref="TransportErrorCode.Unsupported"/>, because changing the mode part-way through would
/// change how sequence numbers, duplicate detection, and ordering interact mid-stream. Different
/// channels keep independent modes.
/// </para>
/// <para>
/// Mixing reliable and unreliable modes is a deliberate design error for the same reason: a receiver
/// cannot safely deduplicate or resequence a sequence space whose guarantees changed underneath it.
/// </para>
/// </remarks>
public enum DeliveryMode
{
    /// <summary>Every payload arrives exactly once and in send order. Lost payloads are retransmitted.</summary>
    ReliableOrdered = 0,

    /// <summary>Every payload arrives exactly once, in any order. Lost payloads are retransmitted.</summary>
    ReliableUnordered = 1,

    /// <summary>Payloads may be lost, but the receiver never accepts an older payload after a newer one.</summary>
    UnreliableSequenced = 2,

    /// <summary>Payloads may be lost, duplicated, or reordered. Fire and forget.</summary>
    Unreliable = 3,
}
