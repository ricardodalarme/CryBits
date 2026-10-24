using System.Buffers;
using CryBits.Protocol.Commands;
using CryBits.Protocol.Framing;
using CryBits.Protocol.Messages;

namespace CryBits.Protocol.Tests.Gameplay;

/// <summary>
/// Gameplay events and keyframes are framed on their declared channels and decode
/// back through the generated registry.
/// </summary>
public sealed class GameplayEventSenderTests
{
    [Fact]
    public void ChatEvent_FramesOnControlAndDecodes()
    {
        var sender = new GameplayEventSender();
        var message = new ChatMessage(GameplayTestData.Actor, ChatChannel.Party, "ready", 250);
        var writer = new ArrayBufferWriter<byte>();

        Assert.True(
            sender.TryFrame(GameplayEventKind.ChatMessage, message, writer, out FrameHeader header, out var error));
        Assert.False(error.IsError);

        FrameReadResult read = FrameCodec.Read(new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));
        Assert.True(read.Success);
        Assert.Equal(MessageIds.ChatMessage, read.Header.MessageId);
        Assert.Equal(MessageChannel.Control, read.Header.Channel);
        Assert.Equal(0u, read.Header.Sequence);
        Assert.Equal(FrameFlags.None, read.Header.Flags);

        Assert.True(MessageRegistry.TryRead(read.Header.MessageId, read.Payload.ToArray(), out object? decoded, out _));
        GameplayTestData.AssertPayloadEqual(message, Assert.IsType<ChatMessage>(decoded));
    }

    [Fact]
    public void EveryEvent_FramesAndDecodes()
    {
        var sender = new GameplayEventSender();

        foreach (var (kind, id, message) in GameplayTestData.EventMessages())
        {
            var writer = new ArrayBufferWriter<byte>();
            Assert.True(sender.TryFrame(kind, message, writer, out FrameHeader header, out var error), kind.ToString());
            Assert.False(error.IsError, kind.ToString());
            Assert.Equal(id, header.MessageId);
            Assert.Equal(MessageChannel.Control, header.Channel);

            FrameReadResult read = FrameCodec.Read(new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));
            Assert.True(read.Success, kind.ToString());
            Assert.True(MessageRegistry.TryRead(read.Header.MessageId, read.Payload.ToArray(), out object? decoded, out _), kind.ToString());
            Assert.NotNull(decoded);
            Assert.Equal(message.GetType(), decoded.GetType());
            GameplayTestData.AssertPayloadEqual(message, decoded);
        }
    }

    [Fact]
    public void EventSequences_AreMonotonicPerChannel()
    {
        var sender = new GameplayEventSender();
        var firstWriter = new ArrayBufferWriter<byte>();
        var secondWriter = new ArrayBufferWriter<byte>();

        Assert.Equal(0u, sender.PeekSequence(MessageChannel.Control));
        Assert.True(sender.TryFrame(GameplayEventKind.LevelUp, new LevelUp(1, 2, 3), firstWriter, out FrameHeader first, out _));
        Assert.True(sender.TryFrame(GameplayEventKind.LevelUp, new LevelUp(1, 3, 4), secondWriter, out FrameHeader second, out _));

        Assert.Equal(0u, first.Sequence);
        Assert.Equal(1u, second.Sequence);
        Assert.Equal(2u, sender.PeekSequence(MessageChannel.Control));
    }

    [Fact]
    public void KeyframeMessages_UseTheirDeclaredChannels()
    {
        var sender = new GameplayEventSender();
        var requestWriter = new ArrayBufferWriter<byte>();
        var responseWriter = new ArrayBufferWriter<byte>();

        Assert.True(sender.TryFrameKeyframe(
            GameplayEventIds.KeyframeRequest,
            new CryBits.Protocol.Messages.KeyframeRequest(GameplayTestData.Map, 4),
            requestWriter,
            out FrameHeader request,
            out var requestError));
        Assert.False(requestError.IsError);
        Assert.Equal(MessageChannel.Control, request.Channel);
        Assert.Equal(0u, request.Sequence);

        Assert.True(sender.TryFrameKeyframe(
            GameplayEventIds.KeyframeResponse,
            new CryBits.Protocol.Messages.KeyframeResponse(GameplayTestData.Map, 5, new byte[] { 1, 2, 3 }),
            responseWriter,
            out FrameHeader response,
            out var responseError));
        Assert.False(responseError.IsError);
        Assert.Equal(MessageChannel.Bulk, response.Channel);
        Assert.Equal(0u, response.Sequence);
    }

    [Fact]
    public void WrongPayloadType_IsRejected()
    {
        var sender = new GameplayEventSender();
        var writer = new ArrayBufferWriter<byte>();

        Assert.False(sender.TryFrame(
            GameplayEventKind.ChatMessage,
            new LevelUp(1, 2, 3),
            writer,
            out _,
            out var error));

        Assert.Equal(GameplayEventSendErrorCode.WrongPayloadType, error.Code);
        Assert.Equal(0, writer.WrittenCount);
    }

    [Fact]
    public void UnknownOrNonEventId_IsRejected()
    {
        var sender = new GameplayEventSender();
        var writer = new ArrayBufferWriter<byte>();

        Assert.False(sender.TryFrameKeyframe(
            MessageIds.ClientHello,
            new ClientHello(default, default, string.Empty, Guid.Empty, 0),
            writer,
            out _,
            out var error));

        Assert.Equal(GameplayEventSendErrorCode.UnknownMessageId, error.Code);
    }

    [Fact]
    public void OversizeKeyframeResponse_IsRejectedByTheChannelLimit()
    {
        var sender = new GameplayEventSender();
        var writer = new ArrayBufferWriter<byte>();
        var oversized = new byte[FrameCodec.MaxPayloadLength + 1];

        Assert.False(sender.TryFrameKeyframe(
            GameplayEventIds.KeyframeResponse,
            new CryBits.Protocol.Messages.KeyframeResponse(GameplayTestData.Map, 1, oversized),
            writer,
            out _,
            out var error));

        Assert.Equal(GameplayEventSendErrorCode.PayloadTooLarge, error.Code);
    }
}
