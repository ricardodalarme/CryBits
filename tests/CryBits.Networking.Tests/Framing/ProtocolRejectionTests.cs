using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using ProtocolErrorMessage = CryBits.Networking.Messages.ProtocolError;

namespace CryBits.Networking.Tests.Framing;

/// <summary>
/// Mapping between framing failures, wire error messages, and the typed
/// rejection, including the fatal/non-fatal boundary and peer detail bounding.
/// </summary>
public sealed class ProtocolRejectionTests
{
    [Theory]
    [InlineData(FrameErrorCode.UnknownChannel, ProtocolErrorCode.BadFrame)]
    [InlineData(FrameErrorCode.OversizePayload, ProtocolErrorCode.BadFrame)]
    [InlineData(FrameErrorCode.CrcMismatch, ProtocolErrorCode.BadFrame)]
    [InlineData(FrameErrorCode.UnknownFlags, ProtocolErrorCode.BadFrame)]
    [InlineData(FrameErrorCode.TrailingBytes, ProtocolErrorCode.BadFrame)]
    [InlineData(FrameErrorCode.UnknownMessage, ProtocolErrorCode.UnknownMessage)]
    public void FromFrame_MapsFatalCodes(FrameErrorCode frameCode, ProtocolErrorCode expected)
    {
        var error = new FrameError(frameCode, "detail");

        ProtocolRejection rejection = ProtocolRejection.FromFrame(error);

        Assert.Equal(expected, rejection.Code);
        Assert.Equal("detail", rejection.Detail);
    }

    [Theory]
    [InlineData(FrameErrorCode.TruncatedHeader)]
    [InlineData(FrameErrorCode.TruncatedPayload)]
    [InlineData(FrameErrorCode.None)]
    public void FromFrame_RejectsNonFatalCodes(FrameErrorCode frameCode)
    {
        var error = new FrameError(frameCode, "read more bytes");

        // Truncation means "retry the same buffer", never "kill the connection".
        Assert.Throws<ArgumentOutOfRangeException>(() => ProtocolRejection.FromFrame(error));
    }

    [Theory]
    [InlineData(0, ProtocolErrorCode.Internal)]
    [InlineData(1, ProtocolErrorCode.BadFrame)]
    [InlineData(11, ProtocolErrorCode.Internal)]
    [InlineData(12, ProtocolErrorCode.Internal)]
    [InlineData(60000, ProtocolErrorCode.Internal)]
    public void FromMessage_MapsWireCodeBoundaries(ushort wire, ProtocolErrorCode expected)
    {
        ProtocolRejection rejection = ProtocolRejection.FromMessage(new ProtocolErrorMessage(wire, "peer detail"));

        Assert.Equal(expected, rejection.Code);

        if (expected != ProtocolErrorCode.Internal)
        {
            Assert.Equal(wire, rejection.WireCode);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(60000)]
    public void FromMessage_UnknownOrAbsentCode_KeepsTheRawWireValue(ushort wire)
    {
        ProtocolRejection rejection = ProtocolRejection.FromMessage(new ProtocolErrorMessage(wire, "peer detail"));

        Assert.Equal(ProtocolErrorCode.Internal, rejection.Code);
        Assert.Contains(
            wire.ToString(System.Globalization.CultureInfo.InvariantCulture),
            rejection.Detail,
            StringComparison.Ordinal);
        Assert.Contains("peer detail", rejection.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void FromMessage_NullDetail_BecomesEmpty()
    {
        ProtocolRejection rejection = ProtocolRejection.FromMessage(new ProtocolErrorMessage(1, null!));

        Assert.Equal(ProtocolErrorCode.BadFrame, rejection.Code);
        Assert.Equal(string.Empty, rejection.Detail);
        Assert.Equal("BadFrame: ", rejection.ToString());
    }

    [Fact]
    public void FromMessage_BoundsAndSanitizesPeerDetail()
    {
        string hostile = new string('x', ProtocolRejection.MaxPeerDetailLength * 4)
            + "\r\n\u0000\u0007tail";

        ProtocolRejection rejection = ProtocolRejection.FromMessage(new ProtocolErrorMessage(1, hostile));

        Assert.True(
            rejection.Detail.Length <= ProtocolRejection.MaxPeerDetailLength + 3,
            "detail length was " + rejection.Detail.Length);
        Assert.DoesNotContain('\r', rejection.Detail);
        Assert.DoesNotContain('\n', rejection.Detail);
        Assert.DoesNotContain('\u0000', rejection.Detail);
        Assert.DoesNotContain('\u0007', rejection.Detail);
        Assert.EndsWith("...", rejection.Detail, StringComparison.Ordinal);

        string text = rejection.ToString();
        Assert.True(
            text.Length <= ProtocolRejection.MaxPeerDetailLength + 4 + 16,
            "formatted length was " + text.Length);
        Assert.DoesNotContain('\n', text);
        Assert.DoesNotContain('\u0000', text);
    }

    [Fact]
    public void FromMessage_ControlCharactersAreReplacedNotDropped()
    {
        ProtocolRejection rejection = ProtocolRejection.FromMessage(
            new ProtocolErrorMessage(1, "line1\nline2\tend"));

        Assert.Equal("line1?line2?end", rejection.Detail);
    }

    [Fact]
    public void ToString_BoundsADirectlyConstructedDetail()
    {
        var rejection = new ProtocolRejection(
            ProtocolErrorCode.BadFrame,
            new string('y', ProtocolRejection.MaxPeerDetailLength + 500));

        string text = rejection.ToString();

        Assert.True(text.Length <= ProtocolRejection.MaxPeerDetailLength + 4 + 16);
        Assert.StartsWith("BadFrame: ", text, StringComparison.Ordinal);
    }
}
