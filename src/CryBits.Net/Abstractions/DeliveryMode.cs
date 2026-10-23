namespace CryBits.Net.Abstractions;

/// <summary>
/// The delivery guarantee applied to a payload on its channel.
/// </summary>
/// <remarks>
/// The mode is chosen per send. A channel normally keeps one mode for its lifetime; mixing modes on a
/// channel is allowed but the receiver then applies each mode's own ordering rules.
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
