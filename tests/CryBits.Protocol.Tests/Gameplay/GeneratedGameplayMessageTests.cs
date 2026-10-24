using System.Buffers;
using CryBits.Protocol.Commands;
using CryBits.Protocol.Messages;
using CryBits.Protocol.Snapshots;
using KeyframeRequest = CryBits.Protocol.Snapshots.KeyframeRequest;
using KeyframeResponse = CryBits.Protocol.Snapshots.KeyframeResponse;

namespace CryBits.Protocol.Tests.Gameplay;

/// <summary>
/// Every gameplay message round-trips through the generated codec, and a
/// representative command and event have frozen wire bytes.
/// </summary>
public sealed class GeneratedGameplayMessageTests
{
    [Fact]
    public void EveryCommand_RoundTripsThroughTheGeneratedCodec()
    {
        foreach (var (kind, id, message) in GameplayTestData.CommandMessages())
        {
            byte[] payload = GameplayTestData.Encode(id, message);
            Assert.True(MessageRegistry.TryRead(id, payload, out object? decoded, out var error), kind.ToString());
            Assert.False(error.IsError, kind.ToString());
            Assert.NotNull(decoded);
            Assert.Equal(message.GetType(), decoded.GetType());
            GameplayTestData.AssertPayloadEqual(message, decoded);
        }
    }

    [Fact]
    public void EveryEvent_RoundTripsThroughTheGeneratedCodec()
    {
        foreach (var (kind, id, message) in GameplayTestData.EventMessages())
        {
            byte[] payload = GameplayTestData.Encode(id, message);
            Assert.True(MessageRegistry.TryRead(id, payload, out object? decoded, out var error), kind.ToString());
            Assert.False(error.IsError, kind.ToString());
            Assert.NotNull(decoded);
            Assert.Equal(message.GetType(), decoded.GetType());
            GameplayTestData.AssertPayloadEqual(message, decoded);
        }
    }

    [Fact]
    public void Move_HasFrozenGoldenBytes()
    {
        var move = new Move(GameplayTestData.Actor, 3, Direction.Right, MovementMode.Run);

        Assert.Equal(
            "07000000030000000201",
            Convert.ToHexString(GameplayTestData.Encode(MessageIds.Move, move)).ToLowerInvariant());
    }

    [Fact]
    public void ChatMessageEvent_HasFrozenGoldenBytes()
    {
        var message = new ChatMessage(GameplayTestData.Actor, ChatChannel.Global, "hi", 100);

        Assert.Equal(
            "0700000001020068696400000000000000",
            Convert.ToHexString(GameplayTestData.Encode(MessageIds.ChatMessage, message)).ToLowerInvariant());
    }

    [Fact]
    public void KeyframeRequest_IsByteCompatibleWithW5DCodec()
    {
        var generated = new CryBits.Protocol.Messages.KeyframeRequest(GameplayTestData.Map, 42);
        byte[] generatedBytes = GameplayTestData.Encode(MessageIds.KeyframeRequest, generated);

        var writer = new ArrayBufferWriter<byte>();
        KeyframeCodec.WriteRequest(writer, new KeyframeRequest(new CryBits.Core.Ids.ZoneId(GameplayTestData.Map), 42));

        Assert.Equal(writer.WrittenSpan.ToArray(), generatedBytes);
        Assert.Equal(20, generatedBytes.Length);
    }

    [Fact]
    public void KeyframeResponse_IsByteCompatibleWithW5DCodec()
    {
        byte[] snapshot = [1, 2, 3, 4, 5];
        var generated = new CryBits.Protocol.Messages.KeyframeResponse(GameplayTestData.Map, 9, snapshot);
        byte[] generatedBytes = GameplayTestData.Encode(MessageIds.KeyframeResponse, generated);

        var writer = new ArrayBufferWriter<byte>();
        KeyframeCodec.WriteResponse(
            writer,
            new KeyframeResponse(new CryBits.Core.Ids.ZoneId(GameplayTestData.Map), 9, snapshot));

        Assert.Equal(writer.WrittenSpan.ToArray(), generatedBytes);
        Assert.Equal(KeyframeCodec.ResponseHeaderSize + snapshot.Length, generatedBytes.Length);
    }

    [Fact]
    public void FixedStrings_RejectOversizedValuesOnWrite()
    {
        var chat = new Chat(GameplayTestData.Actor, 1, ChatChannel.Global, new string('x', 257), string.Empty);
        var writer = new ArrayBufferWriter<byte>();

        Assert.Throws<CryBits.Protocol.Errors.ProtocolEncodeException>(
            () => chat.WriteTo(writer));
    }

    [Fact]
    public void FixedStrings_RejectOversizedLengthOnRead()
    {
        // actor u32, sequence u32, channel u8, fixed-string length u16 = 257, then bytes.
        byte[] payload =
        [
            7, 0, 0, 0,
            1, 0, 0, 0,
            1,
            1, 1,
            .. new byte[257],
        ];

        Assert.False(MessageRegistry.TryRead(MessageIds.Chat, payload, out object? message, out var error));
        Assert.Null(message);
        Assert.True(error.IsError);
        Assert.Equal(CryBits.Protocol.Errors.ProtocolDecodeErrorCode.MalformedPayload, error.Code);
    }
}
