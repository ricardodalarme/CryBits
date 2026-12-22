using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Channels;

/// <summary>
/// One payload committed to a channel, before it is split into fragments.
/// </summary>
/// <param name="Payload">The opaque payload bytes.</param>
/// <param name="Delivery">The delivery guarantee applied to the payload.</param>
/// <param name="EnqueuedAt">
/// The virtual time the application committed the payload. The link's one-way delay is measured from
/// this instant, so time that passes while the payload waits for queue space is not charged twice.
/// </param>
internal readonly record struct OutboundMessage(byte[] Payload, DeliveryMode Delivery, TimeSpan EnqueuedAt);
