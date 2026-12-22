using CryBits.Contracts.Commands;
using System.Buffers;
using CryBits.Networking.Commands;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;

namespace CryBits.Networking.Tests.Gameplay;

/// <summary>
/// Gameplay events and keyframes encode to generated payloads; the caller owns
/// framing and the single per-channel sequence lane.
/// </summary>
public sealed class GameplayEventSenderTests
{
    private static readonly GameplayEventSender Sender = GameplayEventSender.Instance;

    [Fact]
    public void ChatEvent_EncodesAndFramesOnControl()
    {
        var message = new ChatMessage(GameplayTestData.Actor, ChatChannel.Party, "ready", 250);
        Assert.True(Sender.TryEncode(GameplayEventKind.ChatMessage, message, out var payload, out var error));
        Assert.False(error.IsError);

        var sequences = new FrameSequence();
        byte[] frame = Frame(MessageIds.ChatMessage, MessageChannel.Control, payload, sequences);

        FrameReadResult read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));
        Assert.True(read.Success);
        Assert.Equal(MessageIds.ChatMessage, read.Header.MessageId);
        Assert.Equal(MessageChannel.Control, read.Header.Channel);
        Assert.Equal(0u, read.Header.Sequence);
        Assert.Equal(FrameFlags.None, read.Header.Flags);

        Assert.True(MessageRegistry.TryRead(read.Header.MessageId, read.Payload.ToArray(), out object? decoded, out _));
        GameplayTestData.AssertPayloadEqual(message, Assert.IsType<ChatMessage>(decoded));
    }

    [Fact]
    public void EveryEvent_EncodesAndDecodesThroughAFrame()
    {
        var sequences = new FrameSequence();

        foreach (var (kind, id, message) in GameplayTestData.EventMessages())
        {
            Assert.True(Sender.TryEncode(kind, message, out var payload, out var error), kind.ToString());
            Assert.False(error.IsError, kind.ToString());
            Assert.Equal(MessageChannel.Control, MessageChannels.Of(id));

            byte[] frame = Frame(id, MessageChannel.Control, payload, sequences);
            FrameReadResult read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));
            Assert.True(read.Success, kind.ToString());
            Assert.True(MessageRegistry.TryRead(read.Header.MessageId, read.Payload.ToArray(), out object? decoded, out _), kind.ToString());
            Assert.NotNull(decoded);
            Assert.Equal(message.GetType(), decoded.GetType());
            GameplayTestData.AssertPayloadEqual(message, decoded);
        }
    }

    [Fact]
    public void Sequence_IsOwnedByTheCaller()
    {
        var sequences = new FrameSequence();
        Assert.True(Sender.TryEncode(GameplayEventKind.LevelUp, new LevelUp(1, 2, 3), out var first, out _));
        Assert.True(Sender.TryEncode(GameplayEventKind.LevelUp, new LevelUp(1, 3, 4), out var second, out _));

        // Encoding payloads must not advance any sequence lane.
        Assert.Equal(0u, sequences.Peek(MessageChannel.Control));

        byte[] firstFrame = Frame(MessageIds.LevelUp, MessageChannel.Control, first, sequences);
        byte[] secondFrame = Frame(MessageIds.LevelUp, MessageChannel.Control, second, sequences);

        Assert.Equal(0u, FrameCodec.Read(new ReadOnlySequence<byte>(firstFrame)).Header.Sequence);
        Assert.Equal(1u, FrameCodec.Read(new ReadOnlySequence<byte>(secondFrame)).Header.Sequence);
        Assert.Equal(2u, sequences.Peek(MessageChannel.Control));
    }

    [Fact]
    public void KeyframeMessages_ReportTheirDeclaredChannels()
    {
        Assert.True(Sender.TryEncodeKeyframe(
            GameplayEventIds.KeyframeRequest,
            new CryBits.Networking.Messages.KeyframeRequest(GameplayTestData.Map, 4),
            out var requestPayload,
            out var requestError));
        Assert.False(requestError.IsError);
        Assert.Equal(MessageChannel.Control, MessageChannels.Of(GameplayEventIds.KeyframeRequest));

        Assert.True(Sender.TryEncodeKeyframe(
            GameplayEventIds.KeyframeResponse,
            new CryBits.Networking.Messages.KeyframeResponse(GameplayTestData.Map, 5, new byte[] { 1, 2, 3 }),
            out var responsePayload,
            out var responseError));
        Assert.False(responseError.IsError);
        Assert.Equal(MessageChannel.Bulk, MessageChannels.Of(GameplayEventIds.KeyframeResponse));

        Assert.Equal(20, requestPayload.Length);
        Assert.Equal(KeyframeCodec.ResponseHeaderSize + 3, responsePayload.Length);
    }

    [Fact]
    public void WrongPayloadType_IsRejected()
    {
        Assert.False(Sender.TryEncode(GameplayEventKind.ChatMessage, new LevelUp(1, 2, 3), out var payload, out var error));

        Assert.Equal(GameplayEventSendErrorCode.WrongPayloadType, error.Code);
        Assert.True(payload.IsEmpty);
    }

    [Fact]
    public void UnknownOrNonEventId_IsRejected()
    {
        Assert.False(Sender.TryEncodeKeyframe(
            MessageIds.ClientHello,
            new ClientHello(default, default, string.Empty, Guid.Empty, 0),
            out _,
            out var error));
        Assert.Equal(GameplayEventSendErrorCode.UnknownMessageId, error.Code);

        Assert.False(Sender.TryEncodeKeyframe(
            MessageIds.ChatMessage,
            GameplayTestData.EventMessages()[0].Message,
            out _,
            out var eventAsKeyframeError));
        Assert.Equal(GameplayEventSendErrorCode.UnknownMessageId, eventAsKeyframeError.Code);
    }

    [Fact]
    public void UndeclaredKind_IsAStructuredUnknownMessageId()
    {
        var exception = Record.Exception(() =>
        {
            Assert.False(Sender.TryEncode((GameplayEventKind)200, new LevelUp(1, 2, 3), out var payload, out var error));
            Assert.Equal(GameplayEventSendErrorCode.UnknownMessageId, error.Code);
            Assert.True(payload.IsEmpty);
        });

        Assert.Null(exception);
    }

    [Fact]
    public void KeyframeSizeCeiling_MatchesTheW5DCodec()
    {
        var sender = GameplayEventSender.Instance;

        Assert.True(sender.TryEncodeKeyframe(
            GameplayEventIds.KeyframeResponse,
            new CryBits.Networking.Messages.KeyframeResponse(
                GameplayTestData.Map,
                1,
                new byte[KeyframeCodec.MaxKeyframeBytes]),
            out var atLimit,
            out var atLimitError));
        Assert.False(atLimitError.IsError);
        Assert.Equal(FrameCodec.MaxPayloadLength, atLimit.Length);

        Assert.False(sender.TryEncodeKeyframe(
            GameplayEventIds.KeyframeResponse,
            new CryBits.Networking.Messages.KeyframeResponse(
                GameplayTestData.Map,
                1,
                new byte[KeyframeCodec.MaxKeyframeBytes + 1]),
            out var overLimit,
            out var overLimitError));
        Assert.Equal(GameplayEventSendErrorCode.PayloadTooLarge, overLimitError.Code);
        Assert.True(overLimit.IsEmpty);
    }

    private static byte[] Frame(ushort messageId, MessageChannel channel, ReadOnlyMemory<byte> payload, FrameSequence sequences)
    {
        uint sequence = sequences.Next(channel);
        var writer = new ArrayBufferWriter<byte>(FrameCodec.StreamHeaderLength + payload.Length);
        FrameCodec.Write(
            writer,
            FrameCodec.CreateHeader(messageId, FrameFlags.None, channel, sequence, payload.Span),
            payload.Span);
        return writer.WrittenSpan.ToArray();
    }
}
