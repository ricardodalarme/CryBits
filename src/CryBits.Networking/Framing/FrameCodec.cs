using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Framing;

/// <summary>
/// Encodes and decodes the stream and datagram frame formats.
/// </summary>
/// <remarks>
/// <para>
/// A stream frame is
/// <c>u32 payloadLength, u16 messageId, u8 flags, u8 channel, u32 sequence,
/// u32 crc32c, payload</c>. A datagram frame has the same fields without
/// <c>payloadLength</c>: the datagram boundary supplies the payload length.
/// </para>
/// <para>
/// Every multi-byte field is little-endian. Decoding never throws: malformed
/// input produces a <see cref="FrameReadResult"/> whose <see cref="FrameError"/>
/// classifies the failure. Encoding rejects an inconsistent header with
/// <see cref="ArgumentException"/>, because that is a caller defect rather than
/// untrusted input.
/// </para>
/// <para>
/// Decoding validates that the channel byte is one of the four declared channels
/// and that the message id is declared by the schema. It does not require a
/// message to travel on the channel its schema declaration names: the frame
/// channel is a transport routing hint, and <c>MessageChannels.Of</c> remains the
/// authority on the declared channel.
/// </para>
/// </remarks>
public static class FrameCodec
{
    /// <summary>Largest payload a control-channel frame may carry (64 KiB).</summary>
    public const int MaxControlPayloadLength = 64 * 1024;

    /// <summary>Largest payload any other channel may carry (1 MiB).</summary>
    public const int MaxPayloadLength = 1024 * 1024;

    /// <summary>Size of the stream frame header in bytes.</summary>
    public const int StreamHeaderLength = 16;

    /// <summary>Size of the datagram frame header in bytes.</summary>
    public const int DatagramHeaderLength = 12;

    private const int StreamLengthOffset = 0;
    private const int StreamMessageIdOffset = 4;
    private const int StreamFlagsOffset = 6;
    private const int StreamChannelOffset = 7;
    private const int StreamSequenceOffset = 8;
    private const int StreamCrcOffset = 12;

    private const int DatagramMessageIdOffset = 0;
    private const int DatagramFlagsOffset = 2;
    private const int DatagramChannelOffset = 3;
    private const int DatagramSequenceOffset = 4;
    private const int DatagramCrcOffset = 8;

    private const FrameFlags KnownFlags =
        FrameFlags.Compressed | FrameFlags.Fragmented | FrameFlags.ResponseRequired | FrameFlags.Keyframe;

    /// <summary>Returns the payload limit of a channel.</summary>
    /// <param name="channel">Channel whose limit is requested.</param>
    /// <returns>64 KiB for <see cref="MessageChannel.Control"/>, 1 MiB for every other declared channel.</returns>
    public static int GetMaxPayloadLength(MessageChannel channel)
    {
        return channel == MessageChannel.Control ? MaxControlPayloadLength : MaxPayloadLength;
    }

    /// <summary>Builds a header with the payload length and CRC32C already computed.</summary>
    /// <param name="messageId">Stable generated message id.</param>
    /// <param name="flags">Transport flags.</param>
    /// <param name="channel">Logical channel.</param>
    /// <param name="sequence">Per-channel sequence number.</param>
    /// <param name="payload">Payload the header describes.</param>
    /// <returns>A header that <see cref="Write"/> accepts.</returns>
    public static FrameHeader CreateHeader(
        ushort messageId,
        FrameFlags flags,
        MessageChannel channel,
        uint sequence,
        ReadOnlySpan<byte> payload
    )
    {
        return new FrameHeader((uint)payload.Length, messageId, flags, channel, sequence, Crc32C.Compute(payload));
    }

    /// <summary>Writes one length-prefixed stream frame.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="header">Header that describes <paramref name="payload"/>.</param>
    /// <param name="payload">Payload bytes to frame.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The header is inconsistent with the payload: length, channel, message id,
    /// flags, payload limit, or CRC32C.
    /// </exception>
    public static void Write(IBufferWriter<byte> writer, in FrameHeader header, ReadOnlySpan<byte> payload)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ValidateForWrite(header, payload);

        var total = StreamHeaderLength + payload.Length;
        var destination = writer.GetSpan(total);
        var headerBytes = destination[..StreamHeaderLength];
        BinaryPrimitives.WriteUInt32LittleEndian(headerBytes[..], header.PayloadLength);
        BinaryPrimitives.WriteUInt16LittleEndian(headerBytes[StreamMessageIdOffset..], header.MessageId);
        headerBytes[StreamFlagsOffset] = (byte)header.Flags;
        headerBytes[StreamChannelOffset] = (byte)header.Channel;
        BinaryPrimitives.WriteUInt32LittleEndian(headerBytes[StreamSequenceOffset..], header.Sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(headerBytes[StreamCrcOffset..], header.Crc32C);
        payload.CopyTo(destination[StreamHeaderLength..]);
        writer.Advance(total);
    }

    /// <summary>Writes one datagram frame; the datagram boundary supplies the payload length.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="header">Header that describes <paramref name="payload"/>.</param>
    /// <param name="payload">Payload bytes to frame.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The header is inconsistent with the payload: length, channel, message id,
    /// flags, payload limit, or CRC32C.
    /// </exception>
    public static void WriteDatagram(IBufferWriter<byte> writer, in FrameHeader header, ReadOnlySpan<byte> payload)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ValidateForWrite(header, payload);

        var total = DatagramHeaderLength + payload.Length;
        var destination = writer.GetSpan(total);
        var headerBytes = destination[..DatagramHeaderLength];
        BinaryPrimitives.WriteUInt16LittleEndian(headerBytes[..], header.MessageId);
        headerBytes[DatagramFlagsOffset] = (byte)header.Flags;
        headerBytes[DatagramChannelOffset] = (byte)header.Channel;
        BinaryPrimitives.WriteUInt32LittleEndian(headerBytes[DatagramSequenceOffset..], header.Sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(headerBytes[DatagramCrcOffset..], header.Crc32C);
        payload.CopyTo(destination[DatagramHeaderLength..]);
        writer.Advance(total);
    }

    /// <summary>Decodes exactly one stream frame.</summary>
    /// <param name="input">Input bytes; must contain exactly one frame.</param>
    /// <returns>The decoded frame or a structured failure. Never throws for malformed input.</returns>
    /// <remarks>
    /// Use <see cref="ReadFirst"/> when the input may contain a pipelined second
    /// frame; this overload reports those extra bytes as
    /// <see cref="FrameErrorCode.TrailingBytes"/>.
    /// </remarks>
    public static FrameReadResult Read(ReadOnlySequence<byte> input)
    {
        return ReadCore(input, allowTrailing: false);
    }

    /// <summary>Decodes the first stream frame in a possibly pipelined buffer.</summary>
    /// <param name="input">Input bytes; may contain further frames after the first.</param>
    /// <param name="bytesConsumed">Header and payload bytes of the decoded frame, or zero on failure.</param>
    /// <returns>The decoded frame or a structured failure. Never throws for malformed input.</returns>
    public static FrameReadResult ReadFirst(ReadOnlySequence<byte> input, out long bytesConsumed)
    {
        var result = ReadCore(input, allowTrailing: true);
        bytesConsumed = result.BytesConsumed;
        return result;
    }

    /// <summary>Decodes one datagram frame; the datagram boundary supplies the payload length.</summary>
    /// <param name="input">Bytes of exactly one datagram.</param>
    /// <returns>The decoded frame or a structured failure. Never throws for malformed input.</returns>
    public static FrameReadResult ReadDatagram(ReadOnlySequence<byte> input)
    {
        if (input.Length < DatagramHeaderLength)
        {
            return Failure(
                FrameErrorCode.TruncatedHeader,
                "A datagram frame needs "
                    + DatagramHeaderLength.ToString(CultureInfo.InvariantCulture)
                    + " header byte(s) but the datagram carries "
                    + input.Length.ToString(CultureInfo.InvariantCulture)
            );
        }

        Span<byte> headerBytes = stackalloc byte[DatagramHeaderLength];
        input.Slice(0, DatagramHeaderLength).CopyTo(headerBytes);

        var messageId = BinaryPrimitives.ReadUInt16LittleEndian(headerBytes[..]);
        var flags = (FrameFlags)headerBytes[DatagramFlagsOffset];
        var channelByte = headerBytes[DatagramChannelOffset];
        var sequence = BinaryPrimitives.ReadUInt32LittleEndian(headerBytes[DatagramSequenceOffset..]);
        var crc = BinaryPrimitives.ReadUInt32LittleEndian(headerBytes[DatagramCrcOffset..]);

        var invalid = ValidateHeader(messageId, flags, channelByte, out var channel);
        if (invalid.HasValue)
        {
            return invalid.Value;
        }

        var payloadLength = input.Length - DatagramHeaderLength;
        if (payloadLength > GetMaxPayloadLength(channel))
        {
            return Oversize(channel, payloadLength);
        }

        var payload = input.Slice(DatagramHeaderLength, payloadLength);
        var actual = Crc32C.Compute(payload);
        if (actual != crc)
        {
            return CrcFailure(crc, actual);
        }

        var header = new FrameHeader((uint)payloadLength, messageId, flags, channel, sequence, crc);
        return new FrameReadResult(true, header, payload, null) { BytesConsumed = input.Length };
    }

    private static FrameReadResult ReadCore(ReadOnlySequence<byte> input, bool allowTrailing)
    {
        if (input.Length < StreamHeaderLength)
        {
            return Failure(
                FrameErrorCode.TruncatedHeader,
                "A stream frame needs "
                    + StreamHeaderLength.ToString(CultureInfo.InvariantCulture)
                    + " header byte(s) but the input carries "
                    + input.Length.ToString(CultureInfo.InvariantCulture)
            );
        }

        Span<byte> headerBytes = stackalloc byte[StreamHeaderLength];
        input.Slice(0, StreamHeaderLength).CopyTo(headerBytes);

        var payloadLength = BinaryPrimitives.ReadUInt32LittleEndian(headerBytes[..]);
        var messageId = BinaryPrimitives.ReadUInt16LittleEndian(headerBytes[StreamMessageIdOffset..]);
        var flags = (FrameFlags)headerBytes[StreamFlagsOffset];
        var channelByte = headerBytes[StreamChannelOffset];
        var sequence = BinaryPrimitives.ReadUInt32LittleEndian(headerBytes[StreamSequenceOffset..]);
        var crc = BinaryPrimitives.ReadUInt32LittleEndian(headerBytes[StreamCrcOffset..]);

        var invalid = ValidateHeader(messageId, flags, channelByte, out var channel);
        if (invalid.HasValue)
        {
            return invalid.Value;
        }

        if (payloadLength > GetMaxPayloadLength(channel))
        {
            return Oversize(channel, payloadLength);
        }

        var total = StreamHeaderLength + (long)payloadLength;
        if (input.Length < total)
        {
            return Failure(
                FrameErrorCode.TruncatedPayload,
                "The header declares "
                    + payloadLength.ToString(CultureInfo.InvariantCulture)
                    + " payload byte(s) but only "
                    + (input.Length - StreamHeaderLength).ToString(CultureInfo.InvariantCulture)
                    + " remain"
            );
        }

        if (!allowTrailing && input.Length > total)
        {
            return Failure(
                FrameErrorCode.TrailingBytes,
                "The frame ends after "
                    + total.ToString(CultureInfo.InvariantCulture)
                    + " byte(s) but the input carries "
                    + input.Length.ToString(CultureInfo.InvariantCulture)
            );
        }

        var payload = input.Slice(StreamHeaderLength, payloadLength);
        var actual = Crc32C.Compute(payload);
        if (actual != crc)
        {
            return CrcFailure(crc, actual);
        }

        var header = new FrameHeader(payloadLength, messageId, flags, channel, sequence, crc);
        return new FrameReadResult(true, header, payload, null) { BytesConsumed = total };
    }

    private static FrameReadResult? ValidateHeader(
        ushort messageId,
        FrameFlags flags,
        byte channelByte,
        out MessageChannel channel
    )
    {
        channel = default;
        if (channelByte > (byte)MessageChannel.Snapshots)
        {
            return Failure(
                FrameErrorCode.UnknownChannel,
                "Channel "
                    + channelByte.ToString(CultureInfo.InvariantCulture)
                    + " is not declared by the protocol schema"
            );
        }

        channel = (MessageChannel)channelByte;
        if (!MessageChannels.TryGet(messageId, out _))
        {
            return Failure(
                FrameErrorCode.UnknownMessage,
                "Message id "
                    + messageId.ToString(CultureInfo.InvariantCulture)
                    + " is not declared by the protocol schema"
            );
        }

        if ((flags & ~KnownFlags) != 0)
        {
            return Failure(
                FrameErrorCode.UnknownFlags,
                "Flags 0x"
                    + ((byte)flags).ToString("x2", CultureInfo.InvariantCulture)
                    + " set a bit this protocol version does not define"
            );
        }

        return null;
    }

    private static void ValidateForWrite(in FrameHeader header, ReadOnlySpan<byte> payload)
    {
        if (header.PayloadLength != (uint)payload.Length)
        {
            throw new ArgumentException(
                "The header payload length "
                    + header.PayloadLength.ToString(CultureInfo.InvariantCulture)
                    + " does not match the "
                    + payload.Length.ToString(CultureInfo.InvariantCulture)
                    + " supplied byte(s).",
                nameof(header)
            );
        }

        if (
            header.Channel
            is not (
                MessageChannel.Control
                or MessageChannel.Commands
                or MessageChannel.Bulk
                or MessageChannel.Snapshots
            )
        )
        {
            throw new ArgumentException("Unknown message channel " + header.Channel + ".", nameof(header));
        }

        if (!MessageChannels.TryGet(header.MessageId, out _))
        {
            throw new ArgumentException(
                "Message id "
                    + header.MessageId.ToString(CultureInfo.InvariantCulture)
                    + " is not declared by the protocol schema.",
                nameof(header)
            );
        }

        if (header.PayloadLength > GetMaxPayloadLength(header.Channel))
        {
            throw new ArgumentException(
                "The payload exceeds the "
                    + GetMaxPayloadLength(header.Channel).ToString(CultureInfo.InvariantCulture)
                    + "-byte limit of channel "
                    + header.Channel
                    + ".",
                nameof(header)
            );
        }

        if ((header.Flags & ~KnownFlags) != 0)
        {
            throw new ArgumentException("Unknown frame flag " + header.Flags + ".", nameof(header));
        }

        var actual = Crc32C.Compute(payload);
        if (actual != header.Crc32C)
        {
            throw new ArgumentException(
                "The header CRC32C 0x"
                    + header.Crc32C.ToString("x8", CultureInfo.InvariantCulture)
                    + " does not match the payload CRC32C 0x"
                    + actual.ToString("x8", CultureInfo.InvariantCulture)
                    + ".",
                nameof(header)
            );
        }
    }

    private static FrameReadResult Oversize(MessageChannel channel, long payloadLength)
    {
        return Failure(
            FrameErrorCode.OversizePayload,
            "The payload length "
                + payloadLength.ToString(CultureInfo.InvariantCulture)
                + " exceeds the "
                + GetMaxPayloadLength(channel).ToString(CultureInfo.InvariantCulture)
                + "-byte limit of channel "
                + channel
        );
    }

    private static FrameReadResult CrcFailure(uint expected, uint actual)
    {
        return Failure(
            FrameErrorCode.CrcMismatch,
            "CRC32C mismatch: header 0x"
                + expected.ToString("x8", CultureInfo.InvariantCulture)
                + " payload 0x"
                + actual.ToString("x8", CultureInfo.InvariantCulture)
        );
    }

    private static FrameReadResult Failure(FrameErrorCode code, string detail)
    {
        return new FrameReadResult(false, default, default, new FrameError(code, detail));
    }
}
