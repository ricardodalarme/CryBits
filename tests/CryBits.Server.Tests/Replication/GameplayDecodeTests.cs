using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Networking.Commands;
using CryBits.Networking.Messages;
using CryBits.Server.Ingress;
using CryBits.Server.Replication;
using CryBits.Simulation.Buffers;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using ChatCommand = CryBits.Contracts.Commands.ChatCommand;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers the ADR-056 gameplay decode adapter: actor ownership, reverse alias resolution, the frame
/// sequence invariant, and error mapping.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class GameplayDecodeTests
{
    [Fact]
    public void MoveBindsTheTypedCommandToTheSessionActor()
    {
        var harness = new ReplicationHarness();
        harness.Sync();

        byte[] payload = Encode(
            MessageIds.Move,
            new Move(harness.AliasOf(harness.LocalPlayer).Value, 7, (byte)1, MovementMode.Run));

        var buffer = new CommandBuffer();
        CommandDecodeStatus status = Decoder(harness).Decode(
            Frame(harness, harness.LocalPlayer, 7, MessageIds.Move, payload),
            buffer);

        Assert.Equal(CommandDecodeStatus.Decoded, status);
        MoveCommand command = Assert.Single(buffer.Get<MoveCommand>().ToArray());
        Assert.Equal(harness.LocalPlayer, command.Actor);
        Assert.Equal(7u, command.Sequence);
        Assert.Equal((byte)1, command.Heading);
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
            Frame(harness, harness.LocalPlayer, 3, MessageIds.Unequip, Encode(MessageIds.Unequip, new Unequip(actor, 3, EquipmentSlot.Helmet))),
            buffer));
        Assert.Single(buffer.Get<UnequipCommand>().ToArray());
        Assert.Equal(EquipmentSlot.Helmet, buffer.Get<UnequipCommand>()[0].Slot);

        Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(
            Frame(harness, harness.LocalPlayer, 4, MessageIds.Chat, Encode(MessageIds.Chat, new Chat(actor, 4, ChatChannel.Party, "hello", string.Empty))),
            buffer));
        Assert.Single(buffer.Get<ChatCommand>().ToArray());
        Assert.Equal("hello", buffer.Get<ChatCommand>()[0].Message.ToString());
        Assert.Equal(CryBits.Contracts.Commands.ChatChannel.Party, buffer.Get<ChatCommand>()[0].Channel);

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

    }

    [Fact]
    public void EveryDeclaredCommandKindBinds()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        uint actor = harness.AliasOf(harness.LocalPlayer).Value;
        uint target = harness.AliasOf(npc).Value;
        GameplayCommandMessageDecoder decoder = Decoder(harness);
        var buffer = new CommandBuffer();

        var cases = new (ushort Id, object Payload, Func<CommandBuffer, int> Count)[]
        {
            (MessageIds.Move, new Move(actor, 1, (byte)49, MovementMode.Walk), b => b.Get<MoveCommand>().Length),
            (MessageIds.Attack, new Attack(actor, 2, target), b => b.Get<AttackCommand>().Length),
            (MessageIds.UseItem, new UseItem(actor, 3, 0), b => b.Get<UseItemCommand>().Length),
            (MessageIds.UseHotbar, new UseHotbar(actor, 4, 0), b => b.Get<UseHotbarCommand>().Length),
            (MessageIds.Equip, new Equip(actor, 5, 0), b => b.Get<EquipCommand>().Length),
            (MessageIds.Unequip, new Unequip(actor, 6, EquipmentSlot.Armor), b => b.Get<UnequipCommand>().Length),
            (MessageIds.DropItem, new DropItem(actor, 7, 0, 1), b => b.Get<DropItemCommand>().Length),
            (MessageIds.PickupItem, new PickupItem(actor, 8, target), b => b.Get<PickupItemCommand>().Length),
            (MessageIds.ShopBuy, new ShopBuy(actor, 9, ShopId, ReplicationTestKit.ItemId.Value, 1), b => b.Get<ShopBuyCommand>().Length),
            (MessageIds.ShopSell, new ShopSell(actor, 10, ShopId, ReplicationTestKit.ItemId.Value, 1), b => b.Get<ShopSellCommand>().Length),
            (MessageIds.Chat, new Chat(actor, 11, ChatChannel.Local, "hi", string.Empty), b => b.Get<ChatCommand>().Length),
            (MessageIds.PartyInvite, new PartyInvite(actor, 13, target), b => b.Get<PartyInviteCommand>().Length),
            (MessageIds.PartyAccept, new PartyAccept(actor, 14, target), b => b.Get<PartyAcceptCommand>().Length),
            (MessageIds.PartyLeave, new PartyLeave(actor, 15), b => b.Get<PartyLeaveCommand>().Length),
            (MessageIds.TradeInvite, new TradeInvite(actor, 16, target), b => b.Get<TradeInviteCommand>().Length),
            (MessageIds.TradeOffer, new TradeOffer(actor, 17, target, 0, 1), b => b.Get<TradeOfferCommand>().Length),
            (MessageIds.TradeConfirm, new TradeConfirm(actor, 18, target), b => b.Get<TradeConfirmCommand>().Length),
            (MessageIds.TradeCancel, new TradeCancel(actor, 19, target), b => b.Get<TradeCancelCommand>().Length),
            (MessageIds.AllocateStat, new AllocateStat(actor, 20, AttributeKind.Will), b => b.Get<AllocateStatCommand>().Length),
            (MessageIds.Interact, new Interact(actor, 21, target), b => b.Get<InteractCommand>().Length),
            (MessageIds.MoveItem, new MoveItem(actor, 22, 0, 1, 1), b => b.Get<MoveItemCommand>().Length),
            (MessageIds.BindHotbar, new BindHotbar(actor, 23, 0, 1), b => b.Get<BindHotbarCommand>().Length),
            (MessageIds.DialogueChoose, new DialogueChoose(actor, 24, 1, -1), b => b.Get<DialogueChooseCommand>().Length),
            (MessageIds.CancelStatus, new CancelStatus(actor, 25, Guid.Parse("e2203000-0000-4000-8000-000000000002")), b => b.Get<CancelStatusCommand>().Length),
            (MessageIds.CastSpell, new CastSpell(actor, 26, Guid.Parse("e2203000-0000-4000-8000-000000000003"), 0), b => b.Get<CastSpellCommand>().Length),
            (MessageIds.BindSpell, new BindSpell(actor, 27, 0, Guid.Parse("e2203000-0000-4000-8000-000000000003")), b => b.Get<BindSpellCommand>().Length),
            (MessageIds.EventInteract, new EventInteract(actor, 28, 0), b => b.Get<EventInteractCommand>().Length),
            (MessageIds.EventAnswer, new EventAnswer(actor, 29, 0, -1), b => b.Get<EventAnswerCommand>().Length),
        };

        Assert.Equal(Enum.GetValues<GameplayCommandKind>().Length, cases.Length);

        foreach ((ushort id, object payload, Func<CommandBuffer, int> count) in cases)
        {
            var frame = Frame(harness, harness.LocalPlayer, SequenceOf(payload), id, Encode(id, payload));
            Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(frame, buffer));
            Assert.Equal(1, count(buffer));
        }
    }

    [Fact]
    public void TheFirstEntityASessionSeesCanBeTargeted()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        // The player is the only entity, so it holds the first alias the session hands out.
        uint first = harness.AliasOf(harness.LocalPlayer).Value;
        var buffer = new CommandBuffer();
        var decoder = Decoder(harness);
        object[] payloads =
        [
            new CastSpell(first, 1, Guid.Parse("e2203000-0000-4000-8000-000000000003"), first),
            new Attack(first, 2, first),
        ];
        ushort[] ids = [MessageIds.CastSpell, MessageIds.Attack];

        for (var index = 0; index < ids.Length; index++)
        {
            var frame = Frame(harness, harness.LocalPlayer, (uint)index + 1, ids[index], Encode(ids[index], payloads[index]));
            Assert.Equal(CommandDecodeStatus.Decoded, decoder.Decode(frame, buffer));
        }

        Assert.Equal(harness.LocalPlayer, buffer.Get<CastSpellCommand>()[0].Target);
        Assert.Equal(harness.LocalPlayer, buffer.Get<AttackCommand>()[0].Target);
    }

    [Fact]
    public void TradeConfirmBindsTheOfferVersion()
    {
        var harness = new ReplicationHarness();
        EntityHandle other = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        uint actor = harness.AliasOf(harness.LocalPlayer).Value;
        uint target = harness.AliasOf(other).Value;
        var buffer = new CommandBuffer();

        byte[] payload = Encode(MessageIds.TradeConfirm, new TradeConfirm(actor, 4, target, 7));

        CommandDecodeStatus status = Decoder(harness).Decode(
            Frame(harness, harness.LocalPlayer, 4, MessageIds.TradeConfirm, payload),
            buffer);

        Assert.Equal(CommandDecodeStatus.Decoded, status);
        TradeConfirmCommand command = Assert.Single(buffer.Get<TradeConfirmCommand>().ToArray());
        Assert.Equal(harness.LocalPlayer, command.Actor);
        Assert.Equal(4u, command.Sequence);
        Assert.Equal(other, command.Target);
        Assert.Equal(7, command.OfferVersion);
    }

    [Fact]
    public void DialogueChooseBindsNodeAndChoice()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        uint actor = harness.AliasOf(harness.LocalPlayer).Value;
        var buffer = new CommandBuffer();

        byte[] payload = Encode(
            MessageIds.DialogueChoose,
            new DialogueChoose(actor, 4, Node: 2, Choice: DialogueChooseCommand.Leave));

        CommandDecodeStatus status = Decoder(harness).Decode(
            Frame(harness, harness.LocalPlayer, 4, MessageIds.DialogueChoose, payload),
            buffer);

        Assert.Equal(CommandDecodeStatus.Decoded, status);
        DialogueChooseCommand command = Assert.Single(buffer.Get<DialogueChooseCommand>().ToArray());
        Assert.Equal(harness.LocalPlayer, command.Actor);
        Assert.Equal(4u, command.Sequence);
        Assert.Equal(2, command.Node);
        Assert.Equal(DialogueChooseCommand.Leave, command.Choice);
    }

    [Fact]
    public void AnUnknownPayloadShapeIsRejectedByTheBinding()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var buffer = new CommandBuffer();

        // The wire decoder and the binding normally agree on the payload type. This pins the binding's own
        // guard for the case where a caller decodes elsewhere and hands over a mismatched payload.
        var mismatched = new CryBits.Networking.Commands.DecodedGameplayCommand(
            GameplayCommandKind.Move,
            harness.AliasOf(harness.LocalPlayer).Value,
            1,
            new UseItem(harness.AliasOf(harness.LocalPlayer).Value, 1, 0));

        Assert.False(GameplayCommandMessageDecoder.TryBind(
            mismatched,
            harness.LocalPlayer,
            harness.Observer,
            buffer));
        Assert.Empty(buffer.Get<MoveCommand>().ToArray());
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

    private static readonly Guid ShopId = Guid.Parse("01010101-1111-1111-1111-111111111111");

    private static uint SequenceOf(object payload) => payload switch
    {
        Move move => move.Sequence,
        Attack attack => attack.Sequence,
        UseItem useItem => useItem.Sequence,
        UseHotbar useHotbar => useHotbar.Sequence,
        AllocateStat allocate => allocate.Sequence,
        Interact interact => interact.Sequence,
        MoveItem move => move.Sequence,
        BindHotbar bind => bind.Sequence,
        DialogueChoose choose => choose.Sequence,
        Equip equip => equip.Sequence,
        Unequip unequip => unequip.Sequence,
        DropItem drop => drop.Sequence,
        PickupItem pickup => pickup.Sequence,
        ShopBuy buy => buy.Sequence,
        ShopSell sell => sell.Sequence,
        Chat chat => chat.Sequence,
        PartyInvite invite => invite.Sequence,
        PartyAccept accept => accept.Sequence,
        PartyLeave leave => leave.Sequence,
        TradeInvite invite => invite.Sequence,
        TradeOffer offer => offer.Sequence,
        TradeConfirm confirm => confirm.Sequence,
        TradeCancel cancel => cancel.Sequence,
        CancelStatus cancel => cancel.Sequence,
        CastSpell cast => cast.Sequence,
        BindSpell bind => bind.Sequence,
        EventInteract use => use.Sequence,
        EventAnswer answer => answer.Sequence,
        _ => 0,
    };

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
