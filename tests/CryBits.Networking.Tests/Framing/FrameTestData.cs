using System.Buffers;
using System.Buffers.Binary;
using CryBits.Core.Hashing;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Framing;

/// <summary>Builders and raw encoders shared by the framing tests.</summary>
internal static class FrameTestData
{
    internal static readonly ContentHash ContractHash = ContentHash.FromUtf8("w5-c framing test schema");

    internal static ReadOnlySequence<byte> Sequence(byte[] bytes)
    {
        return new ReadOnlySequence<byte>(bytes);
    }

    /// <summary>Builds a multi-segment sequence so bounds handling is exercised across segments.</summary>
    internal static ReadOnlySequence<byte> MultiSegment(params ReadOnlyMemory<byte>[] parts)
    {
        var first = new Segment(parts[0]);
        var last = first;
        for (var i = 1; i < parts.Length; i++)
        {
            last = last.Append(parts[i]);
        }

        return new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        internal Segment(ReadOnlyMemory<byte> memory)
        {
            Memory = memory;
        }

        internal Segment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new Segment(memory) { RunningIndex = RunningIndex + Memory.Length };
            Next = next;
            return next;
        }
    }

    internal static byte[] EncodeStream(in FrameHeader header, byte[] payload)
    {
        var writer = new ArrayBufferWriter<byte>();
        FrameCodec.Write(writer, header, payload);
        return writer.WrittenSpan.ToArray();
    }

    internal static byte[] EncodeDatagram(in FrameHeader header, byte[] payload)
    {
        var writer = new ArrayBufferWriter<byte>();
        FrameCodec.WriteDatagram(writer, header, payload);
        return writer.WrittenSpan.ToArray();
    }

    internal static byte[] Payload(int length)
    {
        var payload = new byte[length];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i * 31 + 7);
        }

        return payload;
    }

    /// <summary>Builds a stream frame without validation, for adversarial inputs.</summary>
    internal static byte[] RawStream(
        uint payloadLength,
        ushort messageId,
        byte flags,
        byte channel,
        uint sequence,
        uint crc,
        byte[] payload
    )
    {
        var bytes = new byte[FrameCodec.StreamHeaderLength + payload.Length];
        Span<byte> span = bytes;
        BinaryPrimitives.WriteUInt32LittleEndian(span[0..], payloadLength);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], messageId);
        span[6] = flags;
        span[7] = channel;
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], crc);
        payload.CopyTo(span[FrameCodec.StreamHeaderLength..]);
        return bytes;
    }

    /// <summary>Builds a datagram frame without validation, for adversarial inputs.</summary>
    internal static byte[] RawDatagram(
        ushort messageId,
        byte flags,
        byte channel,
        uint sequence,
        uint crc,
        byte[] payload
    )
    {
        var bytes = new byte[FrameCodec.DatagramHeaderLength + payload.Length];
        Span<byte> span = bytes;
        BinaryPrimitives.WriteUInt16LittleEndian(span[0..], messageId);
        span[2] = flags;
        span[3] = channel;
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], crc);
        payload.CopyTo(span[FrameCodec.DatagramHeaderLength..]);
        return bytes;
    }

    internal static FrameHeader Header(
        MessageChannel channel,
        FrameFlags flags,
        byte[] payload,
        ushort messageId = MessageIds.ClientHello,
        uint sequence = 1
    )
    {
        return FrameCodec.CreateHeader(messageId, flags, channel, sequence, payload);
    }
}
