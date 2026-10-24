using CryBits.Net.Abstractions;
using CryBits.Net.Quic;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// Locks the explicit channel mapping to the generated protocol's <c>MessageChannel</c> values.
/// </summary>
public sealed class QuicChannelMapTests
{
    [Theory]
    [InlineData(ChannelKind.Control, 0)]
    [InlineData(ChannelKind.Commands, 1)]
    [InlineData(ChannelKind.Bulk, 2)]
    [InlineData(ChannelKind.Snapshots, 3)]
    public void ChannelKind_ToWireValue_MatchesTheGeneratedProtocol(ChannelKind channel, byte expected)
    {
        Assert.Equal(expected, QuicChannelMap.ToWireValue(channel));
    }

    [Theory]
    [InlineData(0, ChannelKind.Control)]
    [InlineData(1, ChannelKind.Commands)]
    [InlineData(2, ChannelKind.Bulk)]
    [InlineData(3, ChannelKind.Snapshots)]
    public void WireValue_ToChannelKind_MatchesTheGeneratedProtocol(byte value, ChannelKind expected)
    {
        Assert.Equal(expected, QuicChannelMap.FromWireValue(value));
    }

    [Theory]
    [InlineData(ChannelKind.Control)]
    [InlineData(ChannelKind.Commands)]
    [InlineData(ChannelKind.Bulk)]
    [InlineData(ChannelKind.Snapshots)]
    public void ChannelMapping_RoundTrips(ChannelKind channel)
    {
        Assert.Equal(channel, QuicChannelMap.FromWireValue(QuicChannelMap.ToWireValue(channel)));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(255)]
    public void UnknownWireValue_IsRejected(byte value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => QuicChannelMap.FromWireValue(value));
    }

    [Fact]
    public void UnknownChannel_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => QuicChannelMap.ToWireValue((ChannelKind)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => QuicChannelMap.GetDeliveryMode((ChannelKind)99));
    }

    [Theory]
    [InlineData(ChannelKind.Control, DeliveryMode.ReliableOrdered, true)]
    [InlineData(ChannelKind.Control, DeliveryMode.ReliableUnordered, false)]
    [InlineData(ChannelKind.Commands, DeliveryMode.ReliableOrdered, true)]
    [InlineData(ChannelKind.Commands, DeliveryMode.Unreliable, false)]
    [InlineData(ChannelKind.Bulk, DeliveryMode.ReliableOrdered, true)]
    [InlineData(ChannelKind.Bulk, DeliveryMode.UnreliableSequenced, false)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.ReliableOrdered, true)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.Unreliable, false)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.UnreliableSequenced, false)]
    [InlineData(ChannelKind.Snapshots, DeliveryMode.ReliableUnordered, false)]
    public void DeliverySupport_MatchesTheTransportGuarantee(
        ChannelKind channel,
        DeliveryMode delivery,
        bool expected)
    {
        Assert.Equal(expected, QuicChannelMap.IsSupported(channel, delivery));
    }

    [Fact]
    public void Datagrams_AreReportedUnavailableRatherThanEmulated()
    {
        Assert.False(QuicTransportCapabilities.SupportsDatagrams);
        Assert.False(QuicTransportCapabilities.SupportsUnreliableSnapshots);
        Assert.False(QuicTransportCapabilities.Capabilities.SupportsUnreliableSnapshots);
        Assert.Contains("datagram", QuicTransportCapabilities.DatagramsUnavailableReason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "ReliableOrdered",
            QuicTransportCapabilities.UnreliableSnapshotsUnavailableReason,
            StringComparison.Ordinal);
    }
}
