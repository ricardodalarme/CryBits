using CryBits.Contracts.Components;
using CryBits.Contracts.Commands;
using System.Buffers;
using CryBits.Networking.Commands;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using KeyframeRequest = CryBits.Networking.Snapshots.KeyframeRequest;
using KeyframeResponse = CryBits.Networking.Snapshots.KeyframeResponse;

namespace CryBits.Networking.Tests.Gameplay;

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
        var move = new Move(GameplayTestData.Actor, 3, (byte)1, MovementMode.Run);

        Assert.Equal(
            "07000000030000000101000000",
            Convert.ToHexString(GameplayTestData.Encode(MessageIds.Move, move)).ToLowerInvariant());
    }

    [Fact]
    public void ChatMessageEvent_HasFrozenGoldenBytes()
    {
        var message = new ChatMessage(GameplayTestData.Actor, ChatChannel.Global, "hi", 100);

        Assert.Equal(
            "0700000001000000020068696400000000000000",
            Convert.ToHexString(GameplayTestData.Encode(MessageIds.ChatMessage, message)).ToLowerInvariant());
    }

    [Fact]
    public void KeyframeRequest_IsByteCompatibleWithW5DCodec()
    {
        var generated = new CryBits.Networking.Messages.KeyframeRequest(GameplayTestData.Map, 42);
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
        var generated = new CryBits.Networking.Messages.KeyframeResponse(GameplayTestData.Map, 9, snapshot);
        byte[] generatedBytes = GameplayTestData.Encode(MessageIds.KeyframeResponse, generated);

        var writer = new ArrayBufferWriter<byte>();
        KeyframeCodec.WriteResponse(
            writer,
            new KeyframeResponse(new CryBits.Core.Ids.ZoneId(GameplayTestData.Map), 9, snapshot));

        Assert.Equal(writer.WrittenSpan.ToArray(), generatedBytes);
        Assert.Equal(KeyframeCodec.ResponseHeaderSize + snapshot.Length, generatedBytes.Length);
    }

    [Fact]
    public void OptionalKiller_AbsenceRoundTrips()
    {
        var died = new EntityDied(GameplayTestData.Actor, null, 100);
        byte[] payload = GameplayTestData.Encode(MessageIds.EntityDied, died);

        Assert.True(MessageRegistry.TryRead(MessageIds.EntityDied, payload, out object? decoded, out var error));
        Assert.False(error.IsError);
        var value = Assert.IsType<EntityDied>(decoded);
        Assert.Null(value.Killer);
        Assert.Equal(100ul, value.Tick);
    }

    [Fact]
    public void OptionalKiller_PresenceRoundTrips()
    {
        var died = new EntityDied(GameplayTestData.Actor, GameplayTestData.Target, 100);
        byte[] payload = GameplayTestData.Encode(MessageIds.EntityDied, died);

        Assert.True(MessageRegistry.TryRead(MessageIds.EntityDied, payload, out object? decoded, out _));
        Assert.Equal(GameplayTestData.Target, Assert.IsType<EntityDied>(decoded).Killer);
    }

    [Fact]
    public void OptionalKiller_TruncatedPresenceIsMalformed()
    {
        // entity u32, presence byte 1, then only two of the four value bytes.
        byte[] payload =
        [
            7, 0, 0, 0,
            1, 0, 0,
            100, 0, 0, 0, 0, 0, 0, 0,
        ];

        Assert.False(MessageRegistry.TryRead(MessageIds.EntityDied, payload, out object? decoded, out var error));
        Assert.Null(decoded);
        Assert.Equal(CryBits.Networking.Errors.ProtocolDecodeErrorCode.MalformedPayload, error.Code);
    }

    [Fact]
    public void FixedStrings_AcceptExactly256Bytes()
    {
        var chat = new Chat(GameplayTestData.Actor, 1, ChatChannel.Local, new string('x', 256), new string('y', 64));
        byte[] payload = GameplayTestData.Encode(MessageIds.Chat, chat);

        Assert.True(MessageRegistry.TryRead(MessageIds.Chat, payload, out object? decoded, out _));
        var value = Assert.IsType<Chat>(decoded);
        Assert.Equal(256, value.Message.Length);
        Assert.Equal(64, value.TargetName.Length);
    }

    [Fact]
    public void FixedStrings_AcceptTheLastWholeMultiByteCharacter()
    {
        // 128 two-byte characters are exactly 256 UTF-8 bytes; 129 would need 258.
        var accepted = new Chat(GameplayTestData.Actor, 1, ChatChannel.Local, new string('é', 128), string.Empty);
        Assert.Equal(256, System.Text.Encoding.UTF8.GetByteCount(accepted.Message));

        byte[] payload = GameplayTestData.Encode(MessageIds.Chat, accepted);
        Assert.True(MessageRegistry.TryRead(MessageIds.Chat, payload, out object? decoded, out _));
        Assert.Equal(accepted.Message, Assert.IsType<Chat>(decoded).Message);

        var oversized = new Chat(GameplayTestData.Actor, 1, ChatChannel.Local, new string('é', 129), string.Empty);
        Assert.Throws<CryBits.Networking.Errors.ProtocolEncodeException>(
            () => GameplayTestData.Encode(MessageIds.Chat, oversized));
    }

    [Fact]
    public void FixedStrings_RejectOversizedTargetName()
    {
        var accepted = new Chat(GameplayTestData.Actor, 1, ChatChannel.Private, "hi", new string('n', 64));
        Assert.NotEmpty(GameplayTestData.Encode(MessageIds.Chat, accepted));

        var oversized = new Chat(GameplayTestData.Actor, 1, ChatChannel.Private, "hi", new string('n', 65));
        Assert.Throws<CryBits.Networking.Errors.ProtocolEncodeException>(
            () => GameplayTestData.Encode(MessageIds.Chat, oversized));
    }

    [Fact]
    public void FixedStrings_RejectOversizedValuesOnWrite()
    {
        var chat = new Chat(GameplayTestData.Actor, 1, ChatChannel.Global, new string('x', 257), string.Empty);
        var writer = new ArrayBufferWriter<byte>();

        Assert.Throws<CryBits.Networking.Errors.ProtocolEncodeException>(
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
        Assert.Equal(CryBits.Networking.Errors.ProtocolDecodeErrorCode.MalformedPayload, error.Code);
    }
}
