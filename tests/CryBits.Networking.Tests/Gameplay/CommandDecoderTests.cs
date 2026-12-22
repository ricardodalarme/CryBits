using CryBits.Contracts.Components;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Networking.Commands;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Gameplay;

/// <summary>
/// The generated command decoder validates identity, sequence, bounds, and
/// authorization and reports every failure structurally.
/// </summary>
public sealed class CommandDecoderTests
{
    private static readonly GeneratedCommandMessageDecoder Decoder = GeneratedCommandMessageDecoder.Instance;

    [Fact]
    public void EveryCommand_DecodesToItsTypedPayload()
    {
        foreach (var (kind, id, message) in GameplayTestData.CommandMessages())
        {
            byte[] payload = GameplayTestData.Encode(id, message);

            Assert.True(Decoder.TryDecode(id, payload, GameplayTestData.Actor, out DecodedGameplayCommand command, out var error));
            Assert.False(error.IsError, kind.ToString());
            Assert.Equal(kind, command.Kind);
            Assert.Equal(GameplayTestData.Actor, command.Actor);
            Assert.Equal(GetSequence(message), command.Sequence);
            GameplayTestData.AssertPayloadEqual(message, command.Payload);
        }
    }

    [Fact]
    public void UnknownMessageId_IsAStructuredError()
    {
        Assert.False(
            Decoder.TryDecode(MessageIds.ServerHello, ReadOnlySpan<byte>.Empty, GameplayTestData.Actor, out _, out var error));

        Assert.Equal(GameplayCommandDecodeErrorCode.UnknownMessageId, error.Code);
        Assert.True(error.IsError);
        Assert.False(string.IsNullOrWhiteSpace(error.Detail));
    }

    [Fact]
    public void EventIds_AreNotCommands()
    {
        byte[] payload = GameplayTestData.Encode(
            MessageIds.ChatMessage,
            new ChatMessage(1, ChatChannel.Local, "hi", 1));

        Assert.False(Decoder.TryDecode(MessageIds.ChatMessage, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.UnknownMessageId, error.Code);
    }

    [Fact]
    public void TruncatedPayload_IsAMalformedPayload()
    {
        byte[] payload = GameplayTestData.Encode(MessageIds.Move, new Move(GameplayTestData.Actor, 1, (byte)49, MovementMode.Walk));

        Assert.False(
            Decoder.TryDecode(MessageIds.Move, payload.AsSpan(0, payload.Length - 1), GameplayTestData.Actor, out _, out var error));

        Assert.Equal(GameplayCommandDecodeErrorCode.MalformedPayload, error.Code);
    }

    [Fact]
    public void TrailingBytes_AreAMalformedPayload()
    {
        byte[] payload = [.. GameplayTestData.Encode(MessageIds.Move, new Move(GameplayTestData.Actor, 1, (byte)49, MovementMode.Walk)), 0];

        Assert.False(Decoder.TryDecode(MessageIds.Move, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.MalformedPayload, error.Code);
    }

    [Fact]
    public void ZeroSequence_IsRejected()
    {
        byte[] payload = GameplayTestData.Encode(MessageIds.Move, new Move(GameplayTestData.Actor, 0, (byte)0, MovementMode.Walk));

        Assert.False(Decoder.TryDecode(MessageIds.Move, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.ZeroSequence, error.Code);
    }

    [Fact]
    public void WrongActor_IsRejected()
    {
        byte[] payload = GameplayTestData.Encode(MessageIds.Attack, new Attack(GameplayTestData.OtherActor, 1, GameplayTestData.Target));

        Assert.False(Decoder.TryDecode(MessageIds.Attack, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.ActorMismatch, error.Code);
    }

    [Fact]
    public void SystemWireChatChannel_IsUnauthorized()
    {
        byte[] payload = GameplayTestData.Encode(
            MessageIds.Chat,
            new Chat(GameplayTestData.Actor, 1, ChatChannel.System, "notice", string.Empty));

        Assert.False(Decoder.TryDecode(MessageIds.Chat, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.Unauthorized, error.Code);
    }

    [Fact]
    public void OversizedChatText_IsAMalformedPayload()
    {
        byte[] payload =
        [
            7, 0, 0, 0,
            1, 0, 0, 0,
            1,
            1, 1,
            .. new byte[257],
            0, 0,
        ];

        Assert.False(Decoder.TryDecode(MessageIds.Chat, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.MalformedPayload, error.Code);
    }

    [Fact]
    public void NegativeSlot_IsOutOfRange()
    {
        byte[] payload = GameplayTestData.Encode(MessageIds.UseItem, new UseItem(GameplayTestData.Actor, 1, -1));

        Assert.False(Decoder.TryDecode(MessageIds.UseItem, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.OutOfRange, error.Code);
    }

    [Fact]
    public void NonPositiveAmount_IsOutOfRange()
    {
        byte[] payload = GameplayTestData.Encode(MessageIds.DropItem, new DropItem(GameplayTestData.Actor, 1, 0, 0));

        Assert.False(Decoder.TryDecode(MessageIds.DropItem, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.OutOfRange, error.Code);
    }

    [Fact]
    public void EmptyContentIdentity_IsOutOfRange()
    {
        byte[] payload = GameplayTestData.Encode(
            MessageIds.ShopBuy,
            new ShopBuy(GameplayTestData.Actor, 1, Guid.Empty, GameplayTestData.Item, 1));

        Assert.False(Decoder.TryDecode(MessageIds.ShopBuy, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.OutOfRange, error.Code);
    }

    [Fact]
    public void EmptyWarpMap_IsOutOfRange()
    {
        byte[] payload = GameplayTestData.Encode(
            MessageIds.Warp,
            new Warp(GameplayTestData.Actor, 1, Guid.Empty, 0, 0));

        Assert.False(Decoder.TryDecode(MessageIds.Warp, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.OutOfRange, error.Code);
    }

    [Fact]
    public void NoneTargetAlias_IsOutOfRange()
    {
        byte[] payload = GameplayTestData.Encode(
            MessageIds.Attack,
            new Attack(GameplayTestData.Actor, 1, WireEntityId.None.Value));

        Assert.False(Decoder.TryDecode(MessageIds.Attack, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.OutOfRange, error.Code);
    }

    [Fact]
    public void UnknownHeading_IsOutOfRange()
    {
        byte[] payload = GameplayTestData.Encode(
            MessageIds.Move,
            new Move(GameplayTestData.Actor, 1, (byte)65, MovementMode.Walk));

        Assert.False(Decoder.TryDecode(MessageIds.Move, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.OutOfRange, error.Code);
    }

    [Fact]
    public void DialogueChooseRejectsANegativeNodeOrAnImpossibleLeaveChoice()
    {
        byte[] negativeNode = GameplayTestData.Encode(
            MessageIds.DialogueChoose,
            new DialogueChoose(GameplayTestData.Actor, 1, Node: -1, Choice: 0));
        byte[] badChoice = GameplayTestData.Encode(
            MessageIds.DialogueChoose,
            new DialogueChoose(GameplayTestData.Actor, 2, Node: 0, Choice: -2));

        Assert.False(Decoder.TryDecode(
            MessageIds.DialogueChoose,
            negativeNode,
            GameplayTestData.Actor,
            out _,
            out var nodeError));
        Assert.Equal(GameplayCommandDecodeErrorCode.OutOfRange, nodeError.Code);

        Assert.False(Decoder.TryDecode(
            MessageIds.DialogueChoose,
            badChoice,
            GameplayTestData.Actor,
            out _,
            out var choiceError));
        Assert.Equal(GameplayCommandDecodeErrorCode.OutOfRange, choiceError.Code);
    }

    [Fact]
    public void ArbitraryBytes_NeverThrow()
    {
        for (int length = 0; length <= 24; length++)
        {
            var payload = new byte[length];
            for (int i = 0; i < payload.Length; i++)
            {
                payload[i] = (byte)(i * 37 + length);
            }

            foreach (GameplayCommandKind kind in Enum.GetValues<GameplayCommandKind>())
            {
                bool decoded = Decoder.TryDecode(
                    GameplayCommandIds.MessageId(kind),
                    payload,
                    GameplayTestData.Actor,
                    out DecodedGameplayCommand command,
                    out GameplayCommandDecodeError error);

                Assert.False(decoded, kind + " length " + length);
                Assert.True(error.IsError, kind + " length " + length);
                Assert.True(command == default, kind + " length " + length);
            }
        }
    }

    [Fact]
    public void FrameSequenceMismatch_IsRejected()
    {
        byte[] payload = GameplayTestData.Encode(
            MessageIds.Move,
            new Move(GameplayTestData.Actor, 9, (byte)49, MovementMode.Walk));

        Assert.False(Decoder.TryDecode(
            MessageIds.Move,
            payload,
            GameplayTestData.Actor,
            8,
            out _,
            out var error));

        Assert.Equal(GameplayCommandDecodeErrorCode.SequenceMismatch, error.Code);
    }

    [Fact]
    public void FrameSequenceMatch_IsAccepted()
    {
        byte[] payload = GameplayTestData.Encode(
            MessageIds.Move,
            new Move(GameplayTestData.Actor, 9, (byte)49, MovementMode.Walk));

        Assert.True(Decoder.TryDecode(
            MessageIds.Move,
            payload,
            GameplayTestData.Actor,
            9,
            out DecodedGameplayCommand command,
            out var error));

        Assert.False(error.IsError);
        Assert.Equal(9u, command.Sequence);
    }

    [Theory]
    [InlineData(MessageIds.Move)]
    [InlineData(MessageIds.Unequip)]
    [InlineData(MessageIds.Chat)]
    public void UndefinedEnumBytes_AreMalformedPayloads(ushort messageId)
    {
        byte[] payload = messageId switch
        {
            MessageIds.Move =>
            [
                7, 0, 0, 0,
                1, 0, 0, 0,
                1, 9,
            ],
            MessageIds.Unequip =>
            [
                7, 0, 0, 0,
                1, 0, 0, 0,
                9,
            ],
            _ =>
            [
                7, 0, 0, 0,
                1, 0, 0, 0,
                9,
                0, 0,
                0, 0,
            ],
        };

        Assert.False(Decoder.TryDecode(messageId, payload, GameplayTestData.Actor, out _, out var error));
        Assert.Equal(GameplayCommandDecodeErrorCode.MalformedPayload, error.Code);
    }

    [Fact]
    public void FuzzWithValidIdentityPrefix_NeverThrows()
    {
        foreach (var (kind, id, _) in GameplayTestData.CommandMessages())
        {
            for (int length = 0; length <= 64; length++)
            {
                var payload = new byte[8 + length];
                payload[0] = 7;
                payload[4] = 1;
                for (int i = 0; i < length; i++)
                {
                    payload[8 + i] = (byte)(i * 29 + length);
                }

                bool decoded = Decoder.TryDecode(
                    id,
                    payload,
                    GameplayTestData.Actor,
                    out DecodedGameplayCommand command,
                    out GameplayCommandDecodeError error);

                if (decoded)
                {
                    Assert.Equal(GameplayTestData.Actor, command.Actor);
                    Assert.Equal(1u, command.Sequence);
                }
                else
                {
                    Assert.True(error.IsError, kind + " length " + length);
                    Assert.True(command == default, kind + " length " + length);
                }
            }
        }
    }

    private static uint GetSequence(object message)
    {
        var property = message.GetType().GetProperty("Sequence");
        Assert.NotNull(property);
        return (uint)property.GetValue(message)!;
    }
}
