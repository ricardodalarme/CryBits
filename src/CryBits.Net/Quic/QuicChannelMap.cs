using CryBits.Net.Abstractions;

namespace CryBits.Net.Quic;

/// <summary>
/// The explicit mapping between the transport's <see cref="ChannelKind"/> and the wire channel byte
/// declared by the generated protocol.
/// </summary>
/// <remarks>
/// <para>
/// The wire values are identical to the generated <c>MessageChannel</c> enum: control is 0, commands is
/// 1, bulk is 2, and snapshots is 3. The mapping is written as a switch instead of a cast so that
/// adding, removing, or reordering a <see cref="ChannelKind"/> is a compile-time failure instead of a
/// silent wire change. A raw numeric cast is never used.
/// </para>
/// <para>
/// The generated protocol assembly is a higher layer than <c>CryBits.Net</c>, so the transport cannot
/// reference <c>MessageChannel</c> directly. The values are therefore restated here and locked by tests.
/// </para>
/// </remarks>
public static class QuicChannelMap
{
    /// <summary>The wire value of <see cref="ChannelKind.Control"/>.</summary>
    public const byte ControlWireValue = 0;

    /// <summary>The wire value of <see cref="ChannelKind.Commands"/>.</summary>
    public const byte CommandsWireValue = 1;

    /// <summary>The wire value of <see cref="ChannelKind.Bulk"/>.</summary>
    public const byte BulkWireValue = 2;

    /// <summary>The wire value of <see cref="ChannelKind.Snapshots"/>.</summary>
    public const byte SnapshotsWireValue = 3;

    /// <summary>Maps a channel to its stable wire byte.</summary>
    /// <param name="channel">The channel to map.</param>
    /// <returns>The channel's declared wire value.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="channel"/> is not defined.</exception>
    public static byte ToWireValue(ChannelKind channel) => channel switch
    {
        ChannelKind.Control => ControlWireValue,
        ChannelKind.Commands => CommandsWireValue,
        ChannelKind.Bulk => BulkWireValue,
        ChannelKind.Snapshots => SnapshotsWireValue,
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "The channel is not defined."),
    };

    /// <summary>Maps a wire byte back to its channel.</summary>
    /// <param name="value">The wire value received from the peer.</param>
    /// <returns>The channel the byte identifies.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The byte is not a declared channel.</exception>
    public static ChannelKind FromWireValue(byte value) => value switch
    {
        ControlWireValue => ChannelKind.Control,
        CommandsWireValue => ChannelKind.Commands,
        BulkWireValue => ChannelKind.Bulk,
        SnapshotsWireValue => ChannelKind.Snapshots,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "The wire channel is not declared."),
    };

    /// <summary>Returns the delivery guarantee QUIC honors on <paramref name="channel"/>.</summary>
    /// <param name="channel">The channel whose semantics are requested.</param>
    /// <returns><see cref="DeliveryMode.ReliableOrdered"/> for every channel.</returns>
    /// <remarks>
    /// <para>
    /// Control, Commands, and Bulk map to reliable ordered streams. Snapshots also map to a reliable
    /// ordered stream because <see cref="System.Net.Quic"/> exposes no datagram API: the sender coalesces
    /// them so only the newest pending snapshot is written, which keeps the "newest state wins" behavior
    /// without pretending to offer loss.
    /// </para>
    /// <para>
    /// A caller that needs an unreliable boundary must check
    /// <see cref="QuicTransportCapabilities.SupportsUnreliableSnapshots"/> first; it is
    /// <see langword="false"/> here.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="channel"/> is not defined.</exception>
    public static DeliveryMode GetDeliveryMode(ChannelKind channel) => channel switch
    {
        ChannelKind.Control or ChannelKind.Commands or ChannelKind.Bulk or ChannelKind.Snapshots =>
            DeliveryMode.ReliableOrdered,
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "The channel is not defined."),
    };

    /// <summary>Returns whether QUIC can honor a requested delivery mode on a channel.</summary>
    /// <param name="channel">The channel the caller is sending on.</param>
    /// <param name="delivery">The requested guarantee.</param>
    /// <returns><see langword="true"/> when the channel's transport guarantee matches the request.</returns>
    public static bool IsSupported(ChannelKind channel, DeliveryMode delivery) =>
        delivery == GetDeliveryMode(channel);
}
