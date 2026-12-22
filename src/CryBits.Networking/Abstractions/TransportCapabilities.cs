namespace CryBits.Networking.Abstractions;

/// <summary>
/// What one established session can do beyond the base channel contract.
/// </summary>
/// <param name="SupportsUnreliableSnapshots">
/// Whether <see cref="ChannelKind.Snapshots"/> can carry <see cref="DeliveryMode.Unreliable"/> or
/// <see cref="DeliveryMode.UnreliableSequenced"/> payloads on this session.
/// </param>
/// <remarks>
/// <para>
/// A transport without a datagram facility must still deliver snapshots. It carries them on a reliable,
/// ordered stream and coalesces them in the sender, so a slow receiver gets the newest snapshot instead
/// of a backlog of stale ones.
/// </para>
/// <para>
/// The flag lets a runtime choose that policy before the first send instead of discovering it from a
/// failure: a caller that needs an unreliable boundary can fail fast or switch to a coalescing policy,
/// while a caller that only needs "newest state wins" can use the reliable snapshot channel unchanged.
/// </para>
/// </remarks>
public readonly record struct TransportCapabilities(bool SupportsUnreliableSnapshots)
{
    /// <summary>A session that carries snapshots on a reliable, coalesced, ordered stream.</summary>
    public static TransportCapabilities ReliableSnapshots { get; } = new(false);

    /// <summary>A session that can drop a snapshot payload instead of retransmitting it.</summary>
    public static TransportCapabilities UnreliableSnapshots { get; } = new(true);
}
