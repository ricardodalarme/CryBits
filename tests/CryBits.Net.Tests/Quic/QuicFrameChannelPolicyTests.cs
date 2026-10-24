using CryBits.Net.Abstractions;
using CryBits.Net.Quic;
using System.Buffers.Binary;
using System.Text;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// Locks the transport-edge rule that a frame may only be written on the channel its header routes on.
/// </summary>
public sealed class QuicFrameChannelPolicyTests
{
    [Theory]
    [InlineData(ChannelKind.Control)]
    [InlineData(ChannelKind.Commands)]
    [InlineData(ChannelKind.Bulk)]
    [InlineData(ChannelKind.Snapshots)]
    public void MatchingStreamFrameChannel_Passes(ChannelKind channel)
    {
        Assert.Null(QuicFrameChannelPolicy.Validate(channel, StreamFrame(channel)));
        Assert.Null(QuicFrameChannelPolicy.ValidateStream(channel, StreamFrame(channel)));
    }

    [Theory]
    [InlineData(ChannelKind.Control, ChannelKind.Commands)]
    [InlineData(ChannelKind.Commands, ChannelKind.Bulk)]
    [InlineData(ChannelKind.Bulk, ChannelKind.Control)]
    public void MismatchedStreamFrameChannel_IsRejected(ChannelKind frameChannel, ChannelKind sendChannel)
    {
        var error = QuicFrameChannelPolicy.Validate(sendChannel, StreamFrame(frameChannel));

        Assert.NotNull(error);
        Assert.Equal(TransportErrorCode.Malformed, error.Value.Code);
        Assert.Contains(frameChannel.ToString(), error.Value.Message, StringComparison.Ordinal);
        Assert.Contains(sendChannel.ToString(), error.Value.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ShortStreamFrame_IsRejectedWithoutReadingPastTheBuffer()
    {
        var error = QuicFrameChannelPolicy.Validate(ChannelKind.Control, new byte[15]);

        Assert.NotNull(error);
        Assert.Equal(TransportErrorCode.Malformed, error.Value.Code);
    }

    [Fact]
    public void UnknownFrameChannel_IsRejected()
    {
        var frame = StreamFrame(ChannelKind.Control);
        frame[7] = 4;

        var error = QuicFrameChannelPolicy.Validate(ChannelKind.Control, frame);

        Assert.NotNull(error);
        Assert.Equal(TransportErrorCode.Malformed, error.Value.Code);
    }

    [Fact]
    public void MatchingDatagramFrameChannel_Passes()
    {
        Assert.Null(QuicFrameChannelPolicy.ValidateDatagram(ChannelKind.Snapshots, DatagramFrame()));
    }

    [Fact]
    public void DatagramLayout_IsNotUsedByTheAuthoritativeStreamCheck()
    {
        // Snapshots travel on a stream here, so a datagram-shaped payload is too short for the
        // stream header and must not be accepted by the transport path.
        var error = QuicFrameChannelPolicy.Validate(ChannelKind.Snapshots, DatagramFrame());

        Assert.NotNull(error);
        Assert.Equal(TransportErrorCode.Malformed, error.Value.Code);
    }

    [Fact]
    public void ShortDatagramFrame_IsRejected()
    {
        var error = QuicFrameChannelPolicy.ValidateDatagram(ChannelKind.Snapshots, new byte[11]);

        Assert.NotNull(error);
        Assert.Equal(TransportErrorCode.Malformed, error.Value.Code);
    }

    [Fact]
    public void ValidationError_DoesNotEchoPayloadBytes()
    {
        var frame = StreamFrame(ChannelKind.Commands, innerLength: 32);
        Encoding.ASCII.GetBytes("peer-detail-secret").CopyTo(frame, QuicFrameChannelPolicy.StreamHeaderLength);

        var error = QuicFrameChannelPolicy.Validate(ChannelKind.Control, frame);

        Assert.NotNull(error);
        Assert.DoesNotContain("peer-detail-secret", error.Value.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultOptions_HaveNoExtraProtocolValidator()
    {
        // The transport still enforces QuicFrameChannelPolicy before this optional hook.
        Assert.Null(new QuicTransportOptions().FrameValidator);
    }

    [Fact]
    public void CustomValidator_CanReturnAStructuredRejection()
    {
        var expected = new TransportError(TransportErrorCode.Unsupported, "The declared channel does not match.");
        var options = new QuicTransportOptions
        {
            FrameValidator = (_, _) => expected,
        };

        var error = options.FrameValidator(ChannelKind.Control, StreamFrame(ChannelKind.Control));

        Assert.True(error.HasValue);
        Assert.Equal(expected, error.Value);
    }

    private static byte[] StreamFrame(ChannelKind channel, int innerLength = 16)
    {
        var frame = new byte[QuicFrameChannelPolicy.StreamHeaderLength + innerLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)innerLength);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), 1);
        frame[6] = 0;
        frame[7] = QuicChannelMap.ToWireValue(channel);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(12), 0);
        return frame;
    }

    private static byte[] DatagramFrame()
    {
        var frame = new byte[QuicFrameChannelPolicy.DatagramHeaderLength + 8];
        BinaryPrimitives.WriteUInt16LittleEndian(frame, 1);
        frame[2] = 0;
        frame[3] = QuicChannelMap.ToWireValue(ChannelKind.Snapshots);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(8), 0);
        return frame;
    }
}
