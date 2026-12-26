using CryBits.Contracts.Chat;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Party;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Shops;
using CryBits.Contracts.Trade;
using System.Buffers;
using CryBits.Client.Commands;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Networking.Commands;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using ContractChatChannel = CryBits.Contracts.Chat.ChatChannel;
using ContractDirection = CryBits.Core.Math.Direction;
using ContractEquipmentSlot = CryBits.Content.Definitions.EquipmentSlot;
using ContractMovementMode = CryBits.Contracts.Movement.MovementMode;

namespace CryBits.Client.Tests.Gameplay;

/// <summary>
/// A typed W3-B command becomes a generated message, a frame, and a decoded wire
/// command without a hand-written layout.
/// </summary>
public sealed class ClientCommandEncoderTests
{
    private static readonly EntityHandle Actor = new(1, 4);
    private static readonly EntityHandle Target = new(2, 7);
    private static readonly EntityHandle SecondTarget = new(3, 2);
    private static readonly WireEntityId WireActor = new(7);
    private static readonly WireEntityId WireTarget = new(21);
    private static readonly WireEntityId WireSecondTarget = new(22);
    private static readonly Guid ShopId = new("11111111-2222-3333-4444-555555555555");
    private static readonly Guid ItemId = new("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public void Move_RoundTripsFromTypedCommandToTypedCommand()
    {
        var encoder = CreateEncoder();
        var command = new MoveCommand(Actor, 1, (byte)1, ContractMovementMode.Run);
        var writer = new ArrayBufferWriter<byte>();

        Assert.True(encoder.TryEncode(command, writer, out CommandEncodeError error));
        Assert.False(error.IsError);

        FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));
        Assert.True(frame.Success);
        Assert.Equal(MessageIds.Move, frame.Header.MessageId);
        Assert.Equal(MessageChannel.Commands, frame.Header.Channel);
        Assert.Equal(command.Sequence, frame.Header.Sequence);

        Assert.True(GeneratedCommandMessageDecoder.Instance.TryDecode(
            frame.Header.MessageId,
            frame.Payload.ToArray(),
            WireActor.Value,
            out DecodedGameplayCommand decoded,
            out GameplayCommandDecodeError decodeError));
        Assert.False(decodeError.IsError);

        var move = Assert.IsType<Move>(decoded.Payload);
        Assert.Equal(command.Actor, Actor);
        Assert.Equal(command.Sequence, move.Sequence);
        Assert.Equal(command.Heading, move.Heading);
        Assert.Equal((byte)command.Mode, (byte)move.Mode);
    }

    [Fact]
    public void EveryCommand_RoundTripsToTheTypedContract()
    {
        var encoder = CreateEncoder();

        foreach (object command in TypedCommands())
        {
            var writer = new ArrayBufferWriter<byte>();
            Assert.True(encoder.TryEncode(command, writer, out CommandEncodeError error), command.GetType().Name);
            Assert.False(error.IsError, command.GetType().Name);

            FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));
            Assert.True(frame.Success, command.GetType().Name);
            Assert.Equal(MessageChannel.Commands, frame.Header.Channel);

            Assert.True(GeneratedCommandMessageDecoder.Instance.TryDecode(
                frame.Header.MessageId,
                frame.Payload.ToArray(),
                WireActor.Value,
                out DecodedGameplayCommand decoded,
                out GameplayCommandDecodeError decodeError), command.GetType().Name);
            Assert.False(decodeError.IsError, command.GetType().Name);

            object roundTripped = ToContract(decoded);
            Assert.Equal(command, roundTripped);
        }
    }

    [Fact]
    public void FrameSequence_IsTheCommandSequence()
    {
        var encoder = CreateEncoder();

        foreach (object command in TypedCommands())
        {
            var writer = new ArrayBufferWriter<byte>();
            uint sequence = SequenceOf(command);
            Assert.True(encoder.TryEncode(command, writer, out _));

            FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));
            Assert.True(frame.Success);
            Assert.Equal(sequence, frame.Header.Sequence);
        }
    }

    [Fact]
    public void NonMonotonicSequence_IsRejected()
    {
        var encoder = CreateEncoder();
        var writer = new ArrayBufferWriter<byte>();

        Assert.True(encoder.TryEncode(new MoveCommand(Actor, 5, (byte)49, ContractMovementMode.Walk), writer, out _));
        Assert.False(encoder.TryEncode(new MoveCommand(Actor, 4, (byte)49, ContractMovementMode.Walk), writer, out CommandEncodeError error));

        Assert.Equal(CommandEncodeErrorCode.InvalidSequence, error.Code);
        Assert.Equal(MessageIds.Move, error.MessageId);
    }

    [Fact]
    public void WrongActor_IsRejected()
    {
        var encoder = CreateEncoder();
        var writer = new ArrayBufferWriter<byte>();

        Assert.False(encoder.TryEncode(
            new MoveCommand(new EntityHandle(9, 1), 1, (byte)49, ContractMovementMode.Walk),
            writer,
            out CommandEncodeError error));

        Assert.Equal(CommandEncodeErrorCode.ActorMismatch, error.Code);
        Assert.Equal(0, writer.WrittenCount);
    }

    [Fact]
    public void UnresolvedTarget_IsRejected()
    {
        var encoder = new ClientCommandEncoder(Actor, WireActor);
        var writer = new ArrayBufferWriter<byte>();

        Assert.False(encoder.TryEncode(new AttackCommand(Actor, 1, Target), writer, out CommandEncodeError error));
        Assert.Equal(CommandEncodeErrorCode.TargetUnresolved, error.Code);
    }

    [Fact]
    public void AttackWithNoTarget_IsSent()
    {
        var encoder = new ClientCommandEncoder(Actor, WireActor);
        var writer = new ArrayBufferWriter<byte>();

        Assert.True(encoder.TryEncode(new AttackCommand(Actor, 1, EntityHandle.None), writer, out _));
        Assert.True(writer.WrittenCount > 0);
    }

    [Fact]
    public void SystemChatChannel_IsUnauthorized()
    {
        var encoder = CreateEncoder();
        var writer = new ArrayBufferWriter<byte>();

        Assert.False(encoder.TryEncode(
            new ChatCommand(Actor, 1, ContractChatChannel.System, FixedString256.From("notice"), default),
            writer,
            out CommandEncodeError error));

        Assert.Equal(CommandEncodeErrorCode.Unauthorized, error.Code);
        Assert.Equal(0, writer.WrittenCount);
    }

    [Fact]
    public void UnknownValue_IsRejected()
    {
        var encoder = CreateEncoder();
        var writer = new ArrayBufferWriter<byte>();

        Assert.False(encoder.TryEncode("not a command", writer, out CommandEncodeError error));
        Assert.Equal(CommandEncodeErrorCode.UnknownCommand, error.Code);
    }

    [Fact]
    public void CommandGeneratorSequence_IsPreservedOnTheWire()
    {
        var generator = new CommandGenerator(Actor);
        var pending = generator.Generate(0, new InputFrame(CryBits.Core.Math.Direction.Left, ContractMovementMode.Walk, false, null, null));
        Assert.Single(pending);
        PendingCommand generated = pending[0];

        var command = new MoveCommand(generator.Actor, generated.Sequence, generated.Heading, generated.Mode);
        var encoder = new ClientCommandEncoder(generator.Actor, WireActor);
        var writer = new ArrayBufferWriter<byte>();

        Assert.True(encoder.TryEncode(command, writer, out _));
        Assert.Equal(generator.Sequence, encoder.LastSequence);

        FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));
        Assert.True(frame.Success);
        Assert.Equal(generated.Sequence, frame.Header.Sequence);

        Assert.True(GeneratedCommandMessageDecoder.Instance.TryDecode(
            frame.Header.MessageId,
            frame.Payload.ToArray(),
            WireActor.Value,
            out DecodedGameplayCommand decoded,
            out _));
        Assert.Equal(generated.Sequence, decoded.Sequence);
    }

    [Fact]
    public void EqualSequence_IsRejected()
    {
        var encoder = CreateEncoder();
        var writer = new ArrayBufferWriter<byte>();

        Assert.True(encoder.TryEncode(new MoveCommand(Actor, 5, (byte)49, ContractMovementMode.Walk), writer, out _));
        Assert.False(encoder.TryEncode(new MoveCommand(Actor, 5, (byte)49, ContractMovementMode.Walk), writer, out CommandEncodeError error));

        Assert.Equal(CommandEncodeErrorCode.InvalidSequence, error.Code);
    }

    [Fact]
    public void CommandAndAllocatedSequence_MustAgree()
    {
        var encoder = CreateEncoder();
        var writer = new ArrayBufferWriter<byte>();
        var command = new MoveCommand(Actor, 4, (byte)49, ContractMovementMode.Walk);

        Assert.False(encoder.TryEncode(command, 5, writer, out CommandEncodeError mismatch));
        Assert.Equal(CommandEncodeErrorCode.InvalidSequence, mismatch.Code);
        Assert.Equal(0, writer.WrittenCount);

        Assert.True(encoder.TryEncode(command, 4, writer, out CommandEncodeError match));
        Assert.False(match.IsError);
    }

    [Fact]
    public void SecondTargetHandle_ResolvesToItsOwnAlias()
    {
        var encoder = CreateEncoder();
        object[] targetCommands =
        [
            new AttackCommand(Actor, 1, SecondTarget),
            new PickupItemCommand(Actor, 2, SecondTarget),
            new PartyInviteCommand(Actor, 3, SecondTarget),
            new PartyAcceptCommand(Actor, 4, SecondTarget),
            new TradeInviteCommand(Actor, 5, SecondTarget),
            new TradeOfferCommand(Actor, 6, SecondTarget, 2, 1),
            new TradeConfirmCommand(Actor, 7, SecondTarget),
            new TradeCancelCommand(Actor, 8, SecondTarget),
        ];

        foreach (object command in targetCommands)
        {
            var writer = new ArrayBufferWriter<byte>();
            Assert.True(encoder.TryEncode(command, writer, out CommandEncodeError error), command.GetType().Name);
            Assert.False(error.IsError, command.GetType().Name);

            FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));
            Assert.True(frame.Success);
            Assert.True(GeneratedCommandMessageDecoder.Instance.TryDecode(
                frame.Header.MessageId,
                frame.Payload.ToArray(),
                WireActor.Value,
                out DecodedGameplayCommand decoded,
                out _));

            uint target = decoded.Payload switch
            {
                Attack attack => attack.Target,
                PickupItem pickup => pickup.GroundItem,
                PartyInvite invite => invite.Target,
                PartyAccept accept => accept.Leader,
                TradeInvite invite => invite.Target,
                TradeOffer offer => offer.Target,
                TradeConfirm confirm => confirm.Target,
                TradeCancel cancel => cancel.Target,
                _ => throw new InvalidOperationException("Unexpected payload " + decoded.Payload.GetType().Name),
            };

            Assert.Equal(WireSecondTarget.Value, target);
        }
    }

    [Fact]
    public void EveryTargetCommand_ResolvesTheConfiguredAlias()
    {
        var encoder = CreateEncoder();
        object[] targetCommands =
        [
            new AttackCommand(Actor, 1, Target),
            new PickupItemCommand(Actor, 2, Target),
            new PartyInviteCommand(Actor, 3, Target),
            new PartyAcceptCommand(Actor, 4, Target),
            new TradeInviteCommand(Actor, 5, Target),
            new TradeOfferCommand(Actor, 6, Target, 2, 1),
            new TradeConfirmCommand(Actor, 7, Target),
            new TradeCancelCommand(Actor, 8, Target),
        ];

        foreach (object command in targetCommands)
        {
            var writer = new ArrayBufferWriter<byte>();
            Assert.True(encoder.TryEncode(command, writer, out _), command.GetType().Name);

            FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));
            Assert.True(GeneratedCommandMessageDecoder.Instance.TryDecode(
                frame.Header.MessageId,
                frame.Payload.ToArray(),
                WireActor.Value,
                out DecodedGameplayCommand decoded,
                out _));

            uint target = decoded.Payload switch
            {
                Attack attack => attack.Target,
                PickupItem pickup => pickup.GroundItem,
                PartyInvite invite => invite.Target,
                PartyAccept accept => accept.Leader,
                TradeInvite invite => invite.Target,
                TradeOffer offer => offer.Target,
                TradeConfirm confirm => confirm.Target,
                TradeCancel cancel => cancel.Target,
                _ => throw new InvalidOperationException("Unexpected payload " + decoded.Payload.GetType().Name),
            };

            Assert.Equal(WireTarget.Value, target);
        }
    }

    [Fact]
    public void UiInitiatedCommands_UseTheSharedSequenceAllocator()
    {
        var generator = new CommandGenerator(Actor);
        var encoder = new ClientCommandEncoder(Actor, WireActor, ResolveTarget);
        object[] commands =
        [
            new ChatCommand(Actor, generator.AllocateSequence(), ContractChatChannel.Global, FixedString256.From("hello"), default),
            new ShopBuyCommand(Actor, generator.AllocateSequence(), new ContentId<ShopDefinition>(ShopId), new ContentId<ItemDefinition>(ItemId), 1),
            new ShopSellCommand(Actor, generator.AllocateSequence(), new ContentId<ShopDefinition>(ShopId), new ContentId<ItemDefinition>(ItemId), 1),
            new PartyInviteCommand(Actor, generator.AllocateSequence(), Target),
            new TradeOfferCommand(Actor, generator.AllocateSequence(), Target, 1, 1),
        ];

        foreach (object command in commands)
        {
            var writer = new ArrayBufferWriter<byte>();
            Assert.True(encoder.TryEncode(command, writer, out CommandEncodeError error), command.GetType().Name);
            Assert.False(error.IsError, command.GetType().Name);
        }

        Assert.Equal(5u, generator.Sequence);
        Assert.Equal(5u, encoder.LastSequence);
    }

    [Fact]
    public void SequenceContinuation_ResumesAfterARecordedValue()
    {
        var generator = new CommandGenerator(Actor, startSequence: 41);
        Assert.Equal(42u, generator.AllocateSequence());
        Assert.Equal(43u, generator.AllocateSequence());

        generator.Reset();
        Assert.Equal(1u, generator.AllocateSequence());
    }

    [Fact]
    public void ContinuationEncoder_AcceptsARecordedSequence()
    {
        var encoder = CreateEncoder();
        var writer = new ArrayBufferWriter<byte>();

        Assert.True(encoder.TryEncode(new MoveCommand(Actor, 42, (byte)49, ContractMovementMode.Walk), writer, out _));
        Assert.Equal(42u, encoder.LastSequence);
        Assert.False(encoder.TryEncode(new MoveCommand(Actor, 41, (byte)49, ContractMovementMode.Walk), writer, out CommandEncodeError error));
        Assert.Equal(CommandEncodeErrorCode.InvalidSequence, error.Code);
    }

    [Fact]
    public void AllocateSequence_RejectsWrap()
    {
        var generator = new CommandGenerator(Actor, startSequence: uint.MaxValue);

        Assert.Throws<InvalidOperationException>(() => generator.AllocateSequence());
    }

    [Fact]
    public void MoveFrame_HasFrozenGoldenBytes()
    {
        var encoder = CreateEncoder();
        var writer = new ArrayBufferWriter<byte>();

        Assert.True(encoder.TryEncode(new MoveCommand(Actor, 1, (byte)1, ContractMovementMode.Run), writer, out _));

        Assert.Equal(
            "0d0000000b00000101000000831f0f3f07000000010000000101000000",
            Convert.ToHexString(writer.WrittenSpan.ToArray()).ToLowerInvariant());
    }

    [Fact]
    public void Reset_AllowsAFreshSequence()
    {
        var encoder = CreateEncoder();
        var writer = new ArrayBufferWriter<byte>();

        Assert.True(encoder.TryEncode(new MoveCommand(Actor, 9, (byte)49, ContractMovementMode.Walk), writer, out _));
        encoder.Reset();

        Assert.True(encoder.TryEncode(new MoveCommand(Actor, 1, (byte)17, ContractMovementMode.Walk), writer, out CommandEncodeError error));
        Assert.False(error.IsError);
    }

    [Fact]
    public void Constructor_RejectsAbsentIdentities()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClientCommandEncoder(EntityHandle.None, WireActor));
        Assert.Throws<ArgumentException>(() => new ClientCommandEncoder(Actor, WireEntityId.None));
    }

    private static ClientCommandEncoder CreateEncoder()
    {
        return new ClientCommandEncoder(Actor, WireActor, ResolveTarget);
    }

    private static bool ResolveTarget(EntityHandle handle, out WireEntityId id)
    {
        if (handle == Target)
        {
            id = WireTarget;
            return true;
        }

        if (handle == SecondTarget)
        {
            id = WireSecondTarget;
            return true;
        }

        id = WireEntityId.None;
        return false;
    }

    private static object[] TypedCommands()
    {
        return
        [
            new MoveCommand(Actor, 1, (byte)1, ContractMovementMode.Run),
            new AttackCommand(Actor, 2, Target),
            new UseItemCommand(Actor, 3, 4),
            new UseHotbarCommand(Actor, 4, 5),
            new EquipCommand(Actor, 5, 6),
            new UnequipCommand(Actor, 6, ContractEquipmentSlot.Armor),
            new DropItemCommand(Actor, 7, 8, 2),
            new PickupItemCommand(Actor, 8, Target),
            new ShopBuyCommand(
                Actor,
                9,
                new ContentId<ShopDefinition>(ShopId),
                new ContentId<ItemDefinition>(ItemId),
                2),
            new ShopSellCommand(
                Actor,
                10,
                new ContentId<ShopDefinition>(ShopId),
                new ContentId<ItemDefinition>(ItemId),
                3),
            new ChatCommand(
                Actor,
                11,
                ContractChatChannel.Global,
                FixedString256.From("hello"),
                FixedString64.From("target")),
            new PartyInviteCommand(Actor, 13, Target),
            new PartyAcceptCommand(Actor, 14, Target),
            new PartyLeaveCommand(Actor, 15),
            new TradeInviteCommand(Actor, 16, Target),
            new TradeOfferCommand(Actor, 17, Target, 9, 4),
            new TradeConfirmCommand(Actor, 18, Target, 3),
            new TradeCancelCommand(Actor, 19, Target),
            new AllocateStatCommand(Actor, 20, CryBits.Content.Definitions.AttributeKind.Agility),
            new DialogueChooseCommand(Actor, 21, 2, DialogueChooseCommand.Leave),
        ];
    }

    private static object ToContract(DecodedGameplayCommand decoded)
    {
        return decoded.Payload switch
        {
            Move move => new MoveCommand(Actor, move.Sequence, move.Heading, (ContractMovementMode)(byte)move.Mode),
            Attack attack => new AttackCommand(Actor, attack.Sequence, FromWire(attack.Target)),
            UseItem use => new UseItemCommand(Actor, use.Sequence, use.InventorySlot),
            UseHotbar use => new UseHotbarCommand(Actor, use.Sequence, use.HotbarSlot),
            Equip equip => new EquipCommand(Actor, equip.Sequence, equip.InventorySlot),
            Unequip unequip => new UnequipCommand(Actor, unequip.Sequence, (ContractEquipmentSlot)(byte)unequip.Slot),
            DropItem drop => new DropItemCommand(Actor, drop.Sequence, drop.InventorySlot, drop.Amount),
            PickupItem pickup => new PickupItemCommand(Actor, pickup.Sequence, FromWire(pickup.GroundItem)),
            ShopBuy buy => new ShopBuyCommand(Actor, buy.Sequence, new ContentId<ShopDefinition>(buy.Shop), new ContentId<ItemDefinition>(buy.Item), buy.Amount),
            ShopSell sell => new ShopSellCommand(Actor, sell.Sequence, new ContentId<ShopDefinition>(sell.Shop), new ContentId<ItemDefinition>(sell.Item), sell.Amount),
            Networking.Messages.Chat chat => new ChatCommand(Actor, chat.Sequence, (ContractChatChannel)(byte)chat.Channel, FixedString256.From(chat.Message), FixedString64.From(chat.TargetName)),
            PartyInvite invite => new PartyInviteCommand(Actor, invite.Sequence, FromWire(invite.Target)),
            PartyAccept accept => new PartyAcceptCommand(Actor, accept.Sequence, FromWire(accept.Leader)),
            PartyLeave leave => new PartyLeaveCommand(Actor, leave.Sequence),
            TradeInvite invite => new TradeInviteCommand(Actor, invite.Sequence, FromWire(invite.Target)),
            TradeOffer offer => new TradeOfferCommand(Actor, offer.Sequence, FromWire(offer.Target), offer.InventorySlot, offer.Amount),
            TradeConfirm confirm => new TradeConfirmCommand(Actor, confirm.Sequence, FromWire(confirm.Target), confirm.Version),
            TradeCancel cancel => new TradeCancelCommand(Actor, cancel.Sequence, FromWire(cancel.Target)),
            AllocateStat allocate => new AllocateStatCommand(Actor, allocate.Sequence, (CryBits.Content.Definitions.AttributeKind)(byte)allocate.Attribute),
            DialogueChoose choose => new DialogueChooseCommand(Actor, choose.Sequence, choose.Node, choose.Choice),
            _ => throw new InvalidOperationException("Unexpected payload " + decoded.Payload.GetType().Name),
        };
    }

    private static EntityHandle FromWire(uint wireId)
    {
        if (wireId == WireTarget.Value)
        {
            return Target;
        }

        if (wireId == WireSecondTarget.Value)
        {
            return SecondTarget;
        }

        throw new InvalidOperationException("Unexpected wire target alias " + wireId);
    }

    private static uint SequenceOf(object command)
    {
        var property = command.GetType().GetProperty("Sequence");
        Assert.NotNull(property);
        return (uint)property.GetValue(command)!;
    }
}
