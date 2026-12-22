namespace CryBits.Networking.Abstractions;

/// <summary>
/// The channel and delivery guarantee requested for one payload.
/// </summary>
/// <param name="Channel">The isolated stream the payload belongs to.</param>
/// <param name="Delivery">The delivery guarantee applied on that stream.</param>
public readonly record struct SendOptions(ChannelKind Channel, DeliveryMode Delivery)
{
    /// <summary>Returns <see langword="true"/> when the channel value is one the transport defines.</summary>
    /// <param name="channel">The value to test.</param>
    /// <returns><see langword="true"/> for a defined <see cref="ChannelKind"/>.</returns>
    public static bool IsDefined(ChannelKind channel) => channel is >= ChannelKind.Control and <= ChannelKind.Snapshots;

    /// <summary>Returns <see langword="true"/> when the delivery value is one the transport defines.</summary>
    /// <param name="delivery">The value to test.</param>
    /// <returns><see langword="true"/> for a defined <see cref="DeliveryMode"/>.</returns>
    public static bool IsDefined(DeliveryMode delivery) =>
        delivery is >= DeliveryMode.ReliableOrdered and <= DeliveryMode.Unreliable;

    /// <summary>Returns <see langword="true"/> when the mode retransmits lost payloads.</summary>
    /// <param name="delivery">The mode to test.</param>
    /// <returns><see langword="true"/> for the two reliable modes.</returns>
    public static bool IsReliable(DeliveryMode delivery) =>
        delivery is DeliveryMode.ReliableOrdered or DeliveryMode.ReliableUnordered;
}
