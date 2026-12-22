using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Tests.Framing;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>
/// Locks the channel policy: the frame header carries a routing hint that the
/// codec preserves verbatim, while <see cref="MessageChannels.Of"/> is the
/// authoritative declared channel from the schema.
/// </summary>
public sealed class ChannelPolicyTests
{
    public static TheoryData<MessageChannel> Channels => new()
    {
        MessageChannel.Control,
        MessageChannel.Commands,
        MessageChannel.Bulk,
        MessageChannel.Snapshots,
    };

    [Theory]
    [MemberData(nameof(Channels))]
    public void StreamFrame_PreservesTheHeaderChannel(MessageChannel channel)
    {
        byte[] payload = FrameTestData.Payload(8);
        FrameHeader header = FrameCodec.CreateHeader(
            MessageIds.ClientHello,
            FrameFlags.None,
            channel,
            7,
            payload);
        byte[] encoded = FrameTestData.EncodeStream(header, payload);

        FrameReadResult result = FrameCodec.Read(FrameTestData.Sequence(encoded));

        Assert.True(result.Success, result.Error?.ToString());
        Assert.Equal(channel, result.Header.Channel);

        // The frame channel is a hint; the schema declaration is still control.
        Assert.Equal(MessageChannel.Control, MessageChannels.Of(MessageIds.ClientHello));
    }

    [Theory]
    [MemberData(nameof(Channels))]
    public void DatagramFrame_PreservesTheHeaderChannel(MessageChannel channel)
    {
        byte[] payload = FrameTestData.Payload(8);
        FrameHeader header = FrameCodec.CreateHeader(
            MessageIds.ClientHello,
            FrameFlags.None,
            channel,
            9,
            payload);
        byte[] encoded = FrameTestData.EncodeDatagram(header, payload);

        FrameReadResult result = FrameCodec.ReadDatagram(FrameTestData.Sequence(encoded));

        Assert.True(result.Success, result.Error?.ToString());
        Assert.Equal(channel, result.Header.Channel);
        Assert.Equal(MessageChannel.Control, MessageChannels.Of(MessageIds.ClientHello));
    }

    [Fact]
    public void DeclaredChannelTable_IsTheSchemaAuthority()
    {
        ushort[] handshakeIds =
        [
            MessageIds.ClientHello,
            MessageIds.ServerHello,
            MessageIds.Authenticate,
            MessageIds.AuthResult,
            MessageIds.SelectCharacter,
            MessageIds.ContentManifest,
            MessageIds.ZoneReady,
            MessageIds.ProtocolError,
        ];

        foreach (ushort id in handshakeIds)
        {
            Assert.Equal(MessageChannel.Control, MessageChannels.Of(id));
        }

        Assert.Null(MessageChannels.Of(0));
        Assert.False(MessageChannels.TryGet(0, out _));
    }
}
