using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Protocol.Messages;
using CryBits.Server.Ingress;
using CryBits.Server.Replication;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using ChatCommand = CryBits.Simulation.Contracts.Commands.ChatCommand;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers the ADR-056 gameplay decode adapter: actor ownership, reverse alias resolution, the frame
/// sequence invariant, and error mapping.
/// </summary>
public sealed class GameplayDecodeTests
{
    [Fact]
    public void MoveBindsTheTypedCommandToTheSessionActor()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        byte[] payload = Encode(
            MessageIds.Move,
            new Move(harness.AliasOf(harness.LocalPlayer).Value, 7, WireDirection.Right, WireMovementMode.Run));

        var buffer = new CommandBuffer();
        CommandDecodeStatus status = Decoder(harness).Decode(
            Frame(harness, harness.LocalPlayer, 7, MessageIds.Move, payload),
            buffer);

        Assert.Equal(CommandDecodeStatus.Decoded, status);
        MoveCommand command = Assert.Single(buffer.Get<MoveCommand>().ToArray());
        Assert.Equal(harness.LocalPlayer, command.Actor);
        Assert.Equal(7u, command.Sequence);
        Assert.Equal(CryBits.Core.Math.Direction.Right, command.Direction);
        Assert.Equal(MovementMode.Run, command.Mode);
    }

    [Fact]
    public void EveryCommandKindBindsItsTypedContract()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        uint actor = harness.AliasOf(harness.LocalPlayer).Value;
        uint target = harness.AliasOf(npc).Value;
        var buffer = new CommandBuffer();
        GameplayCommandMessageDecoder decoder = Decoder(harness);

        Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(
            Frame(harness, harness.LocalPlayer, 1, MessageIds.Attack, Encode(MessageIds.Attack, new Attack(actor, 1, target))),
            buffer));
        Assert.Single(buffer.Get<AttackCommand>().ToArray());

        Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(
            Frame(harness, harness.LocalPlayer, 2, MessageIds.UseItem, Encode(MessageIds.UseItem, new UseItem(actor, 2, 3))),
            buffer));
        Assert.Single(buffer.Get<UseItemCommand>().ToArray());

        Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(
            Frame(harness, harness.LocalPlayer, 3, MessageIds.Unequip, Encode(MessageIds.Unequip, new Unequip(actor, 3, WireEquipmentSlot.Helmet))),
            buffer));
        Assert.Single(buffer.Get<UnequipCommand>().ToArray());
        Assert.Equal(EquipmentSlot.Helmet, buffer.Get<UnequipCommand>()[0].Slot);

        Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(
            Frame(harness, harness.LocalPlayer, 4, MessageIds.Chat, Encode(MessageIds.Chat, new Chat(actor, 4, WireChatChannel.Party, "hello", string.Empty))),
            buffer));
        Assert.Single(buffer.Get<ChatCommand>().ToArray());
        Assert.Equal("hello", buffer.Get<ChatCommand>()[0].Message.ToString());
        Assert.Equal(CryBits.Simulation.Contracts.Commands.ChatChannel.Party, buffer.Get<ChatCommand>()[0].Channel);

        Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(
            Frame(harness, harness.LocalPlayer, 5, MessageIds.PartyLeave, Encode(MessageIds.PartyLeave, new PartyLeave(actor, 5))),
            buffer));
        Assert.Single(buffer.Get<PartyLeaveCommand>().ToArray());

        Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(
            Frame(
                harness,
                harness.LocalPlayer,
                6,
                MessageIds.TradeOffer,
                Encode(MessageIds.TradeOffer, new TradeOffer(actor, 6, target, 1, 2))),
            buffer));
        Assert.Single(buffer.Get<TradeOfferCommand>().ToArray());

        Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(
            Frame(
                harness,
                harness.LocalPlayer,
                7,
                MessageIds.ShopBuy,
                Encode(
                    MessageIds.ShopBuy,
                    new ShopBuy(actor, 7, Guid.Parse("01010101-1111-1111-1111-111111111111"), ReplicationTestKit.ItemId.Value, 2))),
            buffer));
        Assert.Single(buffer.Get<ShopBuyCommand>().ToArray());

        Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(
            Frame(
                harness,
                harness.LocalPlayer,
                8,
                MessageIds.Warp,
                Encode(MessageIds.Warp, new Warp(actor, 8, ReplicationTestKit.Map.Value, 3, 4))),
            buffer));
        Assert.Single(buffer.Get<WarpCommand>().ToArray());
        Assert.Equal(new CryBits.Core.Math.TilePosition(3, 4), buffer.Get<WarpCommand>()[0].Position);
    }

    [Fact]
    public void APayloadNamingAnotherActorIsUnauthorized()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        byte[] payload = Encode(MessageIds.UseItem, new UseItem(harness.AliasOf(harness.LocalPlayer).Value + 1, 1, 0));

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            Decoder(harness).Decode(
                Frame(harness, harness.LocalPlayer, 1, MessageIds.UseItem, payload),
                new CommandBuffer()));

        Assert.Equal(CommandRejectionReason.Unauthorized, exception.Reason);
    }

    [Fact]
    public void APayloadSequenceThatDiffersFromTheFrameIsRejected()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        byte[] payload = Encode(MessageIds.UseItem, new UseItem(harness.AliasOf(harness.LocalPlayer).Value, 9, 0));

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            Decoder(harness).Decode(
                Frame(harness, harness.LocalPlayer, 10, MessageIds.UseItem, payload),
                new CommandBuffer()));

        Assert.Equal(CommandRejectionReason.InvalidSequence, exception.Reason);
    }

    [Fact]
    public void AZeroSequenceIsRejected()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        byte[] payload = Encode(MessageIds.UseItem, new UseItem(harness.AliasOf(harness.LocalPlayer).Value, 0, 0));

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            Decoder(harness).Decode(
                Frame(harness, harness.LocalPlayer, 1, MessageIds.UseItem, payload),
                new CommandBuffer()));

        Assert.Equal(CommandRejectionReason.InvalidSequence, exception.Reason);
    }

    [Fact]
    public void ATargetOutsideTheSessionAliasesIsUnknown()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        byte[] payload = Encode(
            MessageIds.Attack,
            new Attack(harness.AliasOf(harness.LocalPlayer).Value, 1, 4242));

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            Decoder(harness).Decode(
                Frame(harness, harness.LocalPlayer, 1, MessageIds.Attack, payload),
                new CommandBuffer()));

        Assert.Equal(CommandRejectionReason.UnknownTarget, exception.Reason);
    }

    [Fact]
    public void ASessionWithoutAnObserverIsUnauthorized()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        byte[] payload = Encode(
            MessageIds.UseItem,
            new UseItem(harness.AliasOf(harness.LocalPlayer).Value, 1, 0));

        var frame = new CommandFrame(
            ReplicationTestKit.NewSession(70),
            ReplicationTestKit.ZoneId,
            harness.LocalPlayer,
            1,
            MessageChannel.Commands,
            MessageIds.UseItem,
            payload);

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            Decoder(harness).Decode(frame, new CommandBuffer()));

        Assert.Equal(CommandRejectionReason.Unauthorized, exception.Reason);
    }

    [Fact]
    public void ANonCommandMessageIsReportedAsUnknown()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        CommandDecodeStatus status = Decoder(harness).Decode(
            Frame(harness, harness.LocalPlayer, 1, MessageIds.ChatMessage, [0x00]),
            new CommandBuffer());

        Assert.Equal(CommandDecodeStatus.UnknownMessage, status);
    }

    [Fact]
    public void AMalformedPayloadIsInvalidMessage()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            Decoder(harness).Decode(
                Frame(harness, harness.LocalPlayer, 1, MessageIds.UseItem, [0x01, 0x02]),
                new CommandBuffer()));

        Assert.Equal(CommandRejectionReason.InvalidMessage, exception.Reason);
    }

    [Fact]
    public void AnOutOfRangeSlotIsOutOfRange()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        byte[] payload = Encode(
            MessageIds.UseItem,
            new UseItem(harness.AliasOf(harness.LocalPlayer).Value, 1, InventoryState.Capacity + 5));

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            Decoder(harness).Decode(
                Frame(harness, harness.LocalPlayer, 1, MessageIds.UseItem, payload),
                new CommandBuffer()));

        Assert.Equal(CommandRejectionReason.OutOfRange, exception.Reason);
    }

    [Fact]
    public void TheReverseAliasMapIsScopedToTheObserver()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        byte[] payload = Encode(
            MessageIds.Attack,
            new Attack(harness.AliasOf(harness.LocalPlayer).Value, 1, harness.AliasOf(npc).Value));

        var buffer = new CommandBuffer();
        Assert.Equal(CommandDecodeStatus.Decoded, Decoder(harness).Decode(
            Frame(harness, harness.LocalPlayer, 1, MessageIds.Attack, payload),
            buffer));

        Assert.Equal(npc, buffer.Get<AttackCommand>()[0].Target);
        Assert.True(harness.Observer.Aliases.TryResolve(harness.AliasOf(npc), out EntityHandle resolved));
        Assert.Equal(npc, resolved);
    }

    private static GameplayCommandMessageDecoder Decoder(ReplicationHarness harness) =>
        new(harness.Interest);

    private static CommandFrame Frame(
        ReplicationHarness harness,
        EntityHandle actor,
        uint sequence,
        ushort messageId,
        byte[] payload) =>
        new(
            harness.Session,
            ReplicationTestKit.ZoneId,
            actor,
            sequence,
            MessageChannel.Commands,
            messageId,
            payload);

    private static byte[] Encode(ushort messageId, object payload)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(messageId, payload, buffer));
        return buffer.WrittenSpan.ToArray();
    }
}
