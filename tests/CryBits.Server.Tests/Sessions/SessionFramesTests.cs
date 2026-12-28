using System.Buffers;
using CryBits.Core.Hashing;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Sessions;

namespace CryBits.Server.Tests.Sessions;

/// <summary>Verifies generic framing, per-channel sequencing, and handshake decoding.</summary>
public sealed class SessionFramesTests
{
    [Fact]
    public async Task Generic_send_sequences_each_channel_independently()
    {
        var transport = new RecordingTransport();
        var frames = new SessionFrames(transport);
        var payload = new byte[] { 1, 2, 3 };

        await frames.SendAsync(
            MessageIds.ProtocolError,
            MessageChannel.Control,
            payload,
            TestContext.Current.CancellationToken
        );
        await frames.SendAsync(
            MessageIds.ProtocolError,
            MessageChannel.Control,
            payload,
            TestContext.Current.CancellationToken
        );
        await frames.SendAsync(
            MessageIds.ProtocolError,
            MessageChannel.Snapshots,
            payload,
            TestContext.Current.CancellationToken
        );

        var controlFirst = Decode(transport.Sent[0].Payload);
        var controlSecond = Decode(transport.Sent[1].Payload);
        var snapshotFirst = Decode(transport.Sent[2].Payload);

        Assert.Equal(0u, controlFirst.Header.Sequence);
        Assert.Equal(1u, controlSecond.Header.Sequence);
        Assert.Equal(0u, snapshotFirst.Header.Sequence);
        Assert.Equal(MessageChannel.Snapshots, snapshotFirst.Header.Channel);
        Assert.Equal(ChannelKind.Snapshots, transport.Sent[2].Channel);
    }

    [Fact]
    public async Task A_handshake_response_frame_decodes_with_the_frame_codec()
    {
        var transport = new RecordingTransport();
        var frames = new SessionFrames(transport);
        var contentHash = ContentHash.FromUtf8("w7-a handshake");
        var hello = new ServerHello(Guid.CreateVersion7(), 30, 20, contentHash, 1234, 7);

        var payload = new ArrayBufferWriter<byte>(64);
        Assert.True(MessageRegistry.TryWrite(MessageIds.ServerHello, hello, payload));
        await frames.SendAsync(
            MessageIds.ServerHello,
            MessageChannel.Control,
            payload.WrittenMemory,
            TestContext.Current.CancellationToken
        );

        var decoded = Decode(transport.Sent[0].Payload);
        Assert.True(MessageRegistry.TryRead(MessageIds.ServerHello, decoded.Payload.ToArray(), out var read));
        var response = (ServerHello)read!;

        Assert.Equal(MessageIds.ServerHello, decoded.Header.MessageId);
        Assert.Equal(MessageChannel.Control, decoded.Header.Channel);
        Assert.Equal(hello.SessionToken, response.SessionToken);
        Assert.Equal(hello.TickRate, response.TickRate);
        Assert.Equal(hello.SnapshotRate, response.SnapshotRate);
        Assert.Equal(hello.ServerTick, response.ServerTick);
        Assert.Equal(hello.ContentManifestHash, response.ContentManifestHash);
    }

    private static FrameReadResult Decode(byte[] payload)
    {
        var result = FrameCodec.Read(new ReadOnlySequence<byte>(payload));
        Assert.True(result.Success, result.Error?.Detail);
        return result;
    }
}
