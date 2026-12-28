using System.Buffers;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Framing;

/// <summary>Stream frame encoding, decoding, and rejection coverage.</summary>
public sealed class StreamFrameTests
{
    public static TheoryData<MessageChannel> Channels =>
        [MessageChannel.Control, MessageChannel.Commands, MessageChannel.Bulk, MessageChannel.Snapshots];

    [Fact]
    public void RoundTrip_CoversEveryChannelAndFlagCombination()
    {
        var payload = FrameTestData.Payload(97);
        FrameFlags[] flagValues =
        [
            FrameFlags.None,
            FrameFlags.Compressed,
            FrameFlags.Fragmented,
            FrameFlags.ResponseRequired,
            FrameFlags.Keyframe,
            FrameFlags.Compressed | FrameFlags.Fragmented | FrameFlags.ResponseRequired | FrameFlags.Keyframe,
        ];

        foreach (var channel in Enum.GetValues<MessageChannel>())
        {
            foreach (var flags in flagValues)
            {
                var header = FrameTestData.Header(channel, flags, payload, sequence: 42);
                var encoded = FrameTestData.EncodeStream(header, payload);

                var result = FrameCodec.Read(FrameTestData.Sequence(encoded));

                Assert.True(result.Success, result.Error?.ToString());
                Assert.Equal(header, result.Header);
                Assert.Equal(payload, result.Payload.ToArray());
                Assert.Equal(encoded.Length, result.BytesConsumed);
                Assert.Null(result.Error);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Channels))]
    public void RoundTrip_ZeroLengthPayload(MessageChannel channel)
    {
        var header = FrameTestData.Header(channel, FrameFlags.None, []);
        var encoded = FrameTestData.EncodeStream(header, []);

        var result = FrameCodec.Read(FrameTestData.Sequence(encoded));

        Assert.True(result.Success);
        Assert.Equal(0u, result.Header.PayloadLength);
        Assert.Equal(0, result.Payload.Length);
    }

    [Fact]
    public void RoundTrip_MultiSegmentInput()
    {
        var payload = FrameTestData.Payload(300);
        var header = FrameTestData.Header(MessageChannel.Bulk, FrameFlags.Compressed, payload);
        var encoded = FrameTestData.EncodeStream(header, payload);
        var sequence = FrameTestData.MultiSegment(
            encoded.AsMemory(0, 3),
            encoded.AsMemory(3, 20),
            encoded.AsMemory(23)
        );

        var result = FrameCodec.Read(sequence);

        Assert.True(result.Success, result.Error?.ToString());
        Assert.Equal(header, result.Header);
        Assert.Equal(payload, result.Payload.ToArray());
    }

    [Fact]
    public void Read_ReportsCrcMismatch()
    {
        var payload = FrameTestData.Payload(32);
        var header = FrameTestData.Header(MessageChannel.Control, FrameFlags.None, payload);
        var encoded = FrameTestData.EncodeStream(header, payload);
        encoded[^1] ^= 0xFF;

        var result = FrameCodec.Read(FrameTestData.Sequence(encoded));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.CrcMismatch, result.Error!.Value.Code);
        Assert.Equal(0, result.BytesConsumed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    public void Read_ReportsTruncatedHeader(int length)
    {
        var input = new byte[length];

        var result = FrameCodec.Read(FrameTestData.Sequence(input));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.TruncatedHeader, result.Error!.Value.Code);
    }

    [Fact]
    public void Read_ReportsTruncatedPayload()
    {
        var payload = FrameTestData.Payload(40);
        var header = FrameTestData.Header(MessageChannel.Commands, FrameFlags.None, payload);
        var encoded = FrameTestData.EncodeStream(header, payload);
        var truncated = encoded[..^1];

        var result = FrameCodec.Read(FrameTestData.Sequence(truncated));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.TruncatedPayload, result.Error!.Value.Code);
    }

    [Fact]
    public void Read_ReportsTrailingBytes()
    {
        var payload = FrameTestData.Payload(8);
        var header = FrameTestData.Header(MessageChannel.Control, FrameFlags.None, payload);
        var encoded = FrameTestData.EncodeStream(header, payload);
        byte[] withTrailing = [.. encoded, 0xAB];

        var result = FrameCodec.Read(FrameTestData.Sequence(withTrailing));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.TrailingBytes, result.Error!.Value.Code);
    }

    [Fact]
    public void ReadFirst_AllowsPipelinedFrames()
    {
        var firstPayload = FrameTestData.Payload(16);
        var secondPayload = FrameTestData.Payload(24);
        var first = FrameTestData.EncodeStream(
            FrameTestData.Header(MessageChannel.Control, FrameFlags.None, firstPayload, sequence: 1),
            firstPayload
        );
        var second = FrameTestData.EncodeStream(
            FrameTestData.Header(MessageChannel.Control, FrameFlags.None, secondPayload, sequence: 2),
            secondPayload
        );
        byte[] pipelined = [.. first, .. second];

        var firstResult = FrameCodec.ReadFirst(FrameTestData.Sequence(pipelined), out var consumed);
        var secondResult = FrameCodec.Read(FrameTestData.Sequence(pipelined[(int)consumed..]));

        Assert.True(firstResult.Success, firstResult.Error?.ToString());
        Assert.Equal(firstPayload, firstResult.Payload.ToArray());
        Assert.Equal(first.Length, consumed);
        Assert.True(secondResult.Success, secondResult.Error?.ToString());
        Assert.Equal(secondPayload, secondResult.Payload.ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    public void ReadFirst_TruncatedHeader_ConsumesNoBytes(int length)
    {
        var input = new byte[length];

        var result = FrameCodec.ReadFirst(FrameTestData.Sequence(input), out var bytesConsumed);

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.TruncatedHeader, result.Error!.Value.Code);
        Assert.Equal(0, bytesConsumed);
        Assert.Equal(0, result.BytesConsumed);
    }

    [Fact]
    public void ReadFirst_TruncatedPayload_ConsumesNoBytes()
    {
        var payload = FrameTestData.Payload(40);
        var header = FrameTestData.Header(MessageChannel.Commands, FrameFlags.None, payload);
        var encoded = FrameTestData.EncodeStream(header, payload);
        var truncated = encoded[..^1];

        var result = FrameCodec.ReadFirst(FrameTestData.Sequence(truncated), out var bytesConsumed);

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.TruncatedPayload, result.Error!.Value.Code);
        Assert.Equal(0, bytesConsumed);
        Assert.Equal(0, result.BytesConsumed);
    }

    [Theory]
    [InlineData((byte)4)]
    [InlineData((byte)255)]
    public void Read_ReportsUnknownChannel(byte channel)
    {
        var payload = FrameTestData.Payload(4);
        var input = FrameTestData.RawStream(
            (uint)payload.Length,
            MessageIds.ClientHello,
            (byte)FrameFlags.None,
            channel,
            0,
            Crc32C.Compute(payload),
            payload
        );

        var result = FrameCodec.Read(FrameTestData.Sequence(input));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.UnknownChannel, result.Error!.Value.Code);
    }

    [Theory]
    [InlineData((ushort)0)]
    [InlineData((ushort)500)]
    [InlineData(ushort.MaxValue)]
    public void Read_ReportsUnknownMessage(ushort messageId)
    {
        var payload = FrameTestData.Payload(4);
        var input = FrameTestData.RawStream(
            (uint)payload.Length,
            messageId,
            (byte)FrameFlags.None,
            (byte)MessageChannel.Control,
            0,
            Crc32C.Compute(payload),
            payload
        );

        var result = FrameCodec.Read(FrameTestData.Sequence(input));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.UnknownMessage, result.Error!.Value.Code);
    }

    [Fact]
    public void Read_ReportsUnknownFlags()
    {
        var payload = FrameTestData.Payload(4);
        var input = FrameTestData.RawStream(
            (uint)payload.Length,
            MessageIds.ClientHello,
            0x10,
            (byte)MessageChannel.Control,
            0,
            Crc32C.Compute(payload),
            payload
        );

        var result = FrameCodec.Read(FrameTestData.Sequence(input));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.UnknownFlags, result.Error!.Value.Code);
    }

    [Fact]
    public void Read_ReportsOversizeControlPayload()
    {
        var declared = FrameCodec.MaxControlPayloadLength + 1u;
        var payload = FrameTestData.Payload(4);
        var input = FrameTestData.RawStream(
            declared,
            MessageIds.ClientHello,
            (byte)FrameFlags.None,
            (byte)MessageChannel.Control,
            0,
            Crc32C.Compute(payload),
            payload
        );

        var result = FrameCodec.Read(FrameTestData.Sequence(input));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.OversizePayload, result.Error!.Value.Code);
    }

    [Fact]
    public void Read_ReportsOversizeBulkPayload()
    {
        var declared = FrameCodec.MaxPayloadLength + 1u;
        var payload = FrameTestData.Payload(4);
        var input = FrameTestData.RawStream(
            declared,
            MessageIds.ClientHello,
            (byte)FrameFlags.None,
            (byte)MessageChannel.Bulk,
            0,
            Crc32C.Compute(payload),
            payload
        );

        var result = FrameCodec.Read(FrameTestData.Sequence(input));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.OversizePayload, result.Error!.Value.Code);
    }

    [Fact]
    public void Write_RejectsPayloadLengthMismatch()
    {
        var payload = FrameTestData.Payload(8);
        var header = FrameTestData.Header(MessageChannel.Control, FrameFlags.None, payload) with { PayloadLength = 9 };

        Assert.Throws<ArgumentException>(() => FrameTestData.EncodeStream(header, payload));
    }

    [Fact]
    public void Write_RejectsCrcMismatch()
    {
        var payload = FrameTestData.Payload(8);
        var header = FrameTestData.Header(MessageChannel.Control, FrameFlags.None, payload) with { Crc32C = 0 };

        Assert.Throws<ArgumentException>(() => FrameTestData.EncodeStream(header, payload));
    }

    [Fact]
    public void Write_RejectsUnknownMessage()
    {
        var payload = FrameTestData.Payload(8);
        var header = FrameTestData.Header(MessageChannel.Control, FrameFlags.None, payload, messageId: 5000);

        Assert.Throws<ArgumentException>(() => FrameTestData.EncodeStream(header, payload));
    }

    [Fact]
    public void Write_RejectsUnknownChannel()
    {
        var payload = FrameTestData.Payload(8);
        var header = FrameTestData.Header((MessageChannel)9, FrameFlags.None, payload);

        Assert.Throws<ArgumentException>(() => FrameTestData.EncodeStream(header, payload));
    }

    [Fact]
    public void Write_RejectsUnknownFlags()
    {
        var payload = FrameTestData.Payload(8);
        var header = FrameTestData.Header(MessageChannel.Control, (FrameFlags)0x40, payload);

        Assert.Throws<ArgumentException>(() => FrameTestData.EncodeStream(header, payload));
    }

    [Fact]
    public void Write_RejectsOversizeControlPayload()
    {
        var payload = new byte[FrameCodec.MaxControlPayloadLength + 1];
        var header = FrameCodec.CreateHeader(
            MessageIds.ClientHello,
            FrameFlags.None,
            MessageChannel.Control,
            0,
            payload
        );

        Assert.Throws<ArgumentException>(() => FrameTestData.EncodeStream(header, payload));
    }

    [Fact]
    public void ReadFirst_FatalFailure_ConsumesNoBytes()
    {
        var payload = FrameTestData.Payload(32);
        var header = FrameTestData.Header(MessageChannel.Commands, FrameFlags.None, payload);
        var encoded = FrameTestData.EncodeStream(header, payload);
        encoded[FrameCodec.StreamHeaderLength] ^= 0xFF;

        var result = FrameCodec.ReadFirst(FrameTestData.Sequence(encoded), out var bytesConsumed);

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.CrcMismatch, result.Error!.Value.Code);
        Assert.Equal(0, bytesConsumed);
        Assert.Equal(0, result.BytesConsumed);
    }

    [Fact]
    public void Write_RejectsNullWriter()
    {
        var payload = FrameTestData.Payload(4);
        var header = FrameTestData.Header(MessageChannel.Control, FrameFlags.None, payload);

        Assert.Throws<ArgumentNullException>(() => FrameCodec.Write(null!, header, payload));
    }
}
