using CryBits.Net.Abstractions;

namespace CryBits.Net.Quic;

/// <summary>
/// Enforces that a payload is framed for the channel the sender selected.
/// </summary>
/// <remarks>
/// <para>
/// W5-C frames carry both a message id and a routing channel byte. The channel byte is only a
/// routing hint: <c>MessageChannels.Of(id)</c> in the protocol layer remains the authority on the
/// channel a message declares. The transport cannot reference the generated protocol assembly, so it
/// checks the one invariant it can see at its own edge: the frame's routing byte must equal the
/// <see cref="ChannelKind"/> in <see cref="SendOptions"/>.
/// </para>
/// <para>
/// The stream path is authoritative for this transport: every channel, including Snapshots, is written
/// to a reliable ordered QUIC stream, so a payload is validated against the stream frame layout. The
/// datagram layout is retained for a future transport that can send datagrams, but this transport never
/// uses it.
/// </para>
/// <para>
/// Only the header location is read. Payload bytes are never decoded, copied into an error message, or
/// logged. A protocol-aware caller can set <see cref="QuicTransportOptions.FrameValidator"/> to add a
/// <c>MessageChannels.Of</c> check after this equality has already been enforced.
/// </para>
/// </remarks>
public static class QuicFrameChannelPolicy
{
    /// <summary>The fixed stream-frame header length declared by W5-C.</summary>
    public const int StreamHeaderLength = 16;

    /// <summary>The fixed datagram-frame header length declared by W5-C.</summary>
    public const int DatagramHeaderLength = 12;

    private const int StreamChannelOffset = 7;
    private const int DatagramChannelOffset = 3;

    /// <summary>Validates the routing channel of one payload before it is written.</summary>
    /// <param name="channel">The channel the caller selected in <see cref="SendOptions"/>.</param>
    /// <param name="frame">The opaque W5-C frame.</param>
    /// <returns><see langword="null"/> when the frame routes on <paramref name="channel"/>; otherwise a structured error.</returns>
    /// <remarks>
    /// This is the authoritative check for this transport and validates the stream frame layout for
    /// every channel, including Snapshots.
    /// </remarks>
    public static TransportError? Validate(ChannelKind channel, ReadOnlyMemory<byte> frame) =>
        ValidateStream(channel, frame);

    /// <summary>Validates the routing channel of a stream-framed payload.</summary>
    /// <param name="channel">The channel the caller selected in <see cref="SendOptions"/>.</param>
    /// <param name="frame">The opaque W5-C stream frame.</param>
    /// <returns><see langword="null"/> when the frame routes on <paramref name="channel"/>; otherwise a structured error.</returns>
    public static TransportError? ValidateStream(ChannelKind channel, ReadOnlyMemory<byte> frame)
    {
        if (!SendOptions.IsDefined(channel))
        {
            return new TransportError(TransportErrorCode.Malformed, "The send channel is not defined.");
        }

        return ValidateLayout(channel, frame, StreamHeaderLength, StreamChannelOffset, "stream");
    }

    /// <summary>Validates the routing channel of a datagram-framed payload.</summary>
    /// <param name="channel">The channel the caller selected in <see cref="SendOptions"/>.</param>
    /// <param name="frame">The opaque W5-C datagram frame.</param>
    /// <returns><see langword="null"/> when the frame routes on <paramref name="channel"/>; otherwise a structured error.</returns>
    /// <remarks>
    /// No transport in this assembly sends datagram frames today. The check exists so a future datagram
    /// transport reuses the same routing rule instead of restating the offsets.
    /// </remarks>
    public static TransportError? ValidateDatagram(ChannelKind channel, ReadOnlyMemory<byte> frame)
    {
        if (!SendOptions.IsDefined(channel))
        {
            return new TransportError(TransportErrorCode.Malformed, "The send channel is not defined.");
        }

        return ValidateLayout(channel, frame, DatagramHeaderLength, DatagramChannelOffset, "datagram");
    }

    private static TransportError? ValidateLayout(
        ChannelKind channel,
        ReadOnlyMemory<byte> frame,
        int headerLength,
        int channelOffset,
        string layout)
    {
        if (frame.Length < headerLength)
        {
            return new TransportError(
                TransportErrorCode.Malformed,
                $"The payload is shorter than a {layout} frame header.");
        }

        ChannelKind frameChannel;

        try
        {
            frameChannel = QuicChannelMap.FromWireValue(frame.Span[channelOffset]);
        }
        catch (ArgumentOutOfRangeException)
        {
            return new TransportError(
                TransportErrorCode.Malformed,
                "The frame routing channel is not a declared channel.");
        }

        if (frameChannel != channel)
        {
            return new TransportError(
                TransportErrorCode.Malformed,
                $"The frame routes on {frameChannel} but SendOptions selected {channel}.");
        }

        return null;
    }
}
