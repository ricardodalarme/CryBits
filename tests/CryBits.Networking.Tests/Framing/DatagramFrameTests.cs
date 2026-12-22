using System.Buffers;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Framing;

/// <summary>Datagram frames use the datagram boundary instead of a length prefix.</summary>
public sealed class DatagramFrameTests
{
    [Theory]
    [InlineData(MessageChannel.Control)]
    [InlineData(MessageChannel.Commands)]
    [InlineData(MessageChannel.Bulk)]
    [InlineData(MessageChannel.Snapshots)]
    public void RoundTrip_EveryChannel(MessageChannel channel)
    {
        byte[] payload = FrameTestData.Payload(129);
        FrameHeader header = FrameTestData.Header(
            channel,
            FrameFlags.Keyframe | FrameFlags.ResponseRequired,
            payload,
            sequence: 7);
        byte[] encoded = FrameTestData.EncodeDatagram(header, payload);

        Assert.Equal(FrameCodec.DatagramHeaderLength + payload.Length, encoded.Length);

        FrameReadResult result = FrameCodec.ReadDatagram(FrameTestData.Sequence(encoded));

        Assert.True(result.Success, result.Error?.ToString());
        Assert.Equal(header, result.Header);
        Assert.Equal(payload, result.Payload.ToArray());
        Assert.Equal(encoded.Length, result.BytesConsumed);
    }

    [Fact]
    public void RoundTrip_EmptyPayload()
    {
        FrameHeader header = FrameTestData.Header(MessageChannel.Snapshots, FrameFlags.None, []);
        byte[] encoded = FrameTestData.EncodeDatagram(header, []);

        FrameReadResult result = FrameCodec.ReadDatagram(FrameTestData.Sequence(encoded));

        Assert.True(result.Success);
        Assert.Equal(0u, result.Header.PayloadLength);
    }

    [Fact]
    public void RoundTrip_MultiSegmentDatagram()
    {
        byte[] payload = FrameTestData.Payload(200);
        FrameHeader header = FrameTestData.Header(MessageChannel.Snapshots, FrameFlags.None, payload);
        byte[] encoded = FrameTestData.EncodeDatagram(header, payload);
        ReadOnlySequence<byte> sequence = FrameTestData.MultiSegment(
            encoded.AsMemory(0, 5),
            encoded.AsMemory(5, 9),
            encoded.AsMemory(14));

        FrameReadResult result = FrameCodec.ReadDatagram(sequence);

        Assert.True(result.Success, result.Error?.ToString());
        Assert.Equal(payload, result.Payload.ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(11)]
    public void Read_ReportsTruncatedHeader(int length)
    {
        FrameReadResult result = FrameCodec.ReadDatagram(FrameTestData.Sequence(new byte[length]));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.TruncatedHeader, result.Error!.Value.Code);
    }

    [Fact]
    public void Read_ReportsCrcMismatch()
    {
        byte[] payload = FrameTestData.Payload(16);
        FrameHeader header = FrameTestData.Header(MessageChannel.Snapshots, FrameFlags.None, payload);
        byte[] encoded = FrameTestData.EncodeDatagram(header, payload);
        encoded[^2] ^= 0x01;

        FrameReadResult result = FrameCodec.ReadDatagram(FrameTestData.Sequence(encoded));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.CrcMismatch, result.Error!.Value.Code);
    }

    [Fact]
    public void Read_ReportsUnknownChannel()
    {
        byte[] payload = FrameTestData.Payload(4);
        byte[] encoded = FrameTestData.RawDatagram(
            MessageIds.ClientHello,
            (byte)FrameFlags.None,
            7,
            0,
            Crc32C.Compute(payload),
            payload);

        FrameReadResult result = FrameCodec.ReadDatagram(FrameTestData.Sequence(encoded));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.UnknownChannel, result.Error!.Value.Code);
    }

    [Fact]
    public void Read_ReportsUnknownMessage()
    {
        byte[] payload = FrameTestData.Payload(4);
        byte[] encoded = FrameTestData.RawDatagram(
            999,
            (byte)FrameFlags.None,
            (byte)MessageChannel.Snapshots,
            0,
            Crc32C.Compute(payload),
            payload);

        FrameReadResult result = FrameCodec.ReadDatagram(FrameTestData.Sequence(encoded));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.UnknownMessage, result.Error!.Value.Code);
    }

    [Fact]
    public void Read_ReportsOversizePayload()
    {
        byte[] payload = new byte[FrameCodec.MaxControlPayloadLength + 1];
        byte[] encoded = FrameTestData.RawDatagram(
            MessageIds.ClientHello,
            (byte)FrameFlags.None,
            (byte)MessageChannel.Control,
            0,
            Crc32C.Compute(payload),
            payload);

        FrameReadResult result = FrameCodec.ReadDatagram(FrameTestData.Sequence(encoded));

        Assert.False(result.Success);
        Assert.Equal(FrameErrorCode.OversizePayload, result.Error!.Value.Code);
    }

    [Fact]
    public void Write_RejectsOversizeBulkPayload()
    {
        byte[] payload = new byte[FrameCodec.MaxPayloadLength + 1];
        FrameHeader header = FrameCodec.CreateHeader(
            MessageIds.ClientHello,
            FrameFlags.None,
            MessageChannel.Bulk,
            0,
            payload);

        Assert.Throws<ArgumentException>(() => FrameTestData.EncodeDatagram(header, payload));
    }
}
