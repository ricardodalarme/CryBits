using CryBits.Contracts.Components;
using CryBits.Content.Definitions;
using System.Buffers;
using CryBits.Core.Ids;
using CryBits.Networking.Commands;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Contracts.Commands;

namespace CryBits.Client.Commands;

/// <summary>Resolves a local entity handle to its session-scoped wire alias.</summary>
/// <param name="handle">Local generational handle.</param>
/// <param name="wireId">Session-scoped alias when the handle is visible.</param>
/// <returns><see langword="true"/> when the replica knows the alias.</returns>
public delegate bool WireEntityLookup(EntityHandle handle, out WireEntityId wireId);

/// <summary>Classifies why a typed command could not be encoded.</summary>
public enum CommandEncodeErrorCode : byte
{
    /// <summary>No failure occurred.</summary>
    None = 0,

    /// <summary>The value is not one of the W3-B command contracts.</summary>
    UnknownCommand = 1,

    /// <summary>The command names an actor other than this encoder's actor.</summary>
    ActorMismatch = 2,

    /// <summary>The command sequence is zero or not greater than the last sent sequence.</summary>
    InvalidSequence = 3,

    /// <summary>A target handle has no session-scoped alias.</summary>
    TargetUnresolved = 4,

    /// <summary>The command carries a value a client may not send, such as the system chat channel.</summary>
    Unauthorized = 5,

    /// <summary>The generated encoder rejected a field value.</summary>
    InvalidValue = 6,

    /// <summary>The encoded payload exceeds the commands channel limit.</summary>
    PayloadTooLarge = 7,
}

/// <summary>A structured, non-throwing command encode failure.</summary>
/// <param name="Code">Failure classification.</param>
/// <param name="MessageId">Generated id of the message that was attempted, or zero.</param>
/// <param name="Detail">Deterministic detail.</param>
public readonly record struct CommandEncodeError(
    CommandEncodeErrorCode Code,
    ushort MessageId,
    string Detail)
{
    /// <summary>Returns whether this value describes a failure.</summary>
    public bool IsError => Code != CommandEncodeErrorCode.None;

    /// <inheritdoc />
    public override string ToString() => Code + ": " + Detail;
}

/// <summary>
/// Encodes typed W3-B commands into generated protocol messages and frames them
/// on the commands channel.
/// </summary>
/// <remarks>
/// <para>
/// There is no hand-written wire layout: every command becomes its typed
/// generated message in <c>CryBits.Networking.Messages</c> and is framed by
/// <see cref="FrameCodec"/>. The frame sequence is the command's own monotonic
/// sequence, which is the sequence <see cref="CommandGenerator"/> allocated and
/// the sequence the server echoes in a rejection.
/// </para>
/// <para>
/// The encoder refuses a non-monotonic or zero sequence, an actor other than
/// the configured actor, a target the replica cannot resolve to a session alias,
/// and a client-sent <see cref="ChatChannel.System"/>. Failures are returned as
/// <see cref="CommandEncodeError"/>; encoding a valid command never throws for
/// gameplay values.
/// </para>
/// </remarks>
public sealed class ClientCommandEncoder
{
    private readonly EntityHandle _actor;
    private readonly WireEntityId _wireActor;
    private readonly WireEntityLookup? _resolveTarget;
    private uint _lastSequence;

    /// <summary>Creates an encoder for one session.</summary>
    /// <param name="actor">The local actor handle the typed commands name.</param>
    /// <param name="wireActor">The actor's session-scoped alias.</param>
    /// <param name="resolveTarget">
    /// Resolves target handles to aliases, or <see langword="null"/> when the
    /// caller only sends commands without targets.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="actor"/> is <see cref="EntityHandle.None"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="wireActor"/> is <see cref="WireEntityId.None"/>.</exception>
    public ClientCommandEncoder(
        EntityHandle actor,
        WireEntityId wireActor,
        WireEntityLookup? resolveTarget = null)
    {
        if (actor.IsNone)
        {
            throw new ArgumentOutOfRangeException(nameof(actor), actor, "An encoder needs a real actor.");
        }

        if (wireActor.IsNone)
        {
            throw new ArgumentException("An encoder needs a real actor alias.", nameof(wireActor));
        }

        _actor = actor;
        _wireActor = wireActor;
        _resolveTarget = resolveTarget;
    }

    /// <summary>The local actor handle this encoder accepts.</summary>
    public EntityHandle Actor => _actor;

    /// <summary>The session-scoped actor alias this encoder writes.</summary>
    public WireEntityId WireActor => _wireActor;

    /// <summary>The last sequence successfully framed; zero before the first command.</summary>
    public uint LastSequence => _lastSequence;

    /// <summary>Forgets the last sequence for a new session.</summary>
    public void Reset() => _lastSequence = 0;

    /// <summary>Encodes one typed command and enforces the frame sequence invariant.</summary>
    /// <param name="command">A W3-B command contract value.</param>
    /// <param name="sequence">
    /// The sequence the caller allocated, normally with
    /// <see cref="CommandGenerator.AllocateSequence"/>. It must equal the
    /// sequence carried by <paramref name="command"/> so the payload and the
    /// frame header cannot disagree.
    /// </param>
    /// <param name="destination">Destination buffer writer.</param>
    /// <param name="error">Structured failure on failure.</param>
    /// <returns><see langword="true"/> when the frame was written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> or <paramref name="destination"/> is <see langword="null"/>.</exception>
    public bool TryEncode(object command, uint sequence, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(destination);

        if (!TryDescribe(command, out GameplayCommandKind kind, out uint commandSequence))
        {
            return Fail(CommandEncodeErrorCode.UnknownCommand, 0, "The value is not a W3-B command contract.", out error);
        }

        if (commandSequence != sequence)
        {
            return Fail(
                CommandEncodeErrorCode.InvalidSequence,
                GameplayCommandIds.MessageId(kind),
                "The command sequence " + commandSequence.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " does not match the allocated frame sequence " + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".",
                out error);
        }

        return TryEncode(command, destination, out error);
    }

    /// <summary>Encodes one typed command into a framed commands-channel message.</summary>
    /// <param name="command">A W3-B command contract value.</param>
    /// <param name="destination">Destination buffer writer.</param>
    /// <param name="error">Structured failure on failure.</param>
    /// <returns><see langword="true"/> when the frame was written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is <see langword="null"/>.</exception>
    public bool TryEncode(object command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(destination);

        return command switch
        {
            MoveCommand move => EncodeMove(move, destination, out error),
            AttackCommand attack => EncodeAttack(attack, destination, out error),
            UseItemCommand useItem => EncodeUseItem(useItem, destination, out error),
            UseHotbarCommand useHotbar => EncodeUseHotbar(useHotbar, destination, out error),
            EquipCommand equip => EncodeEquip(equip, destination, out error),
            UnequipCommand unequip => EncodeUnequip(unequip, destination, out error),
            DropItemCommand drop => EncodeDropItem(drop, destination, out error),
            PickupItemCommand pickup => EncodePickupItem(pickup, destination, out error),
            ShopBuyCommand buy => EncodeShopBuy(buy, destination, out error),
            ShopSellCommand sell => EncodeShopSell(sell, destination, out error),
            ChatCommand chat => EncodeChat(chat, destination, out error),
            PartyInviteCommand invite => EncodeTargetCommand(invite.Actor, invite.Sequence, invite.Target, GameplayCommandKind.PartyInvite, destination, out error),
            PartyAcceptCommand accept => EncodeTargetCommand(accept.Actor, accept.Sequence, accept.Leader, GameplayCommandKind.PartyAccept, destination, out error),
            PartyLeaveCommand leave => EncodePartyLeave(leave, destination, out error),
            TradeInviteCommand invite => EncodeTargetCommand(invite.Actor, invite.Sequence, invite.Target, GameplayCommandKind.TradeInvite, destination, out error),
            TradeOfferCommand offer => EncodeTradeOffer(offer, destination, out error),
            TradeConfirmCommand confirm => EncodeTradeConfirm(confirm, destination, out error),
            TradeCancelCommand cancel => EncodeTargetCommand(cancel.Actor, cancel.Sequence, cancel.Target, GameplayCommandKind.TradeCancel, destination, out error),
            AllocateStatCommand allocate => EncodeAllocateStat(allocate, destination, out error),
            CancelStatusCommand cancel => EncodeCancelStatus(cancel, destination, out error),
            CastSpellCommand cast => EncodeCastSpell(cast, destination, out error),
            BindSpellCommand spell => Validate(spell.Actor, spell.Sequence, GameplayCommandKind.BindSpell, out error)
                && Frame(GameplayCommandKind.BindSpell, new BindSpell(_wireActor.Value, spell.Sequence, spell.HotbarSlot, spell.SpellId.Value), spell.Sequence, destination, out error),
            InteractCommand interact => EncodeInteract(interact, destination, out error),
            MoveItemCommand move => Validate(move.Actor, move.Sequence, GameplayCommandKind.MoveItem, out error)
                && Frame(GameplayCommandKind.MoveItem, new MoveItem(_wireActor.Value, move.Sequence, move.From, move.To, move.Amount), move.Sequence, destination, out error),
            BindHotbarCommand bind => Validate(bind.Actor, bind.Sequence, GameplayCommandKind.BindHotbar, out error)
                && Frame(GameplayCommandKind.BindHotbar, new BindHotbar(_wireActor.Value, bind.Sequence, bind.HotbarSlot, bind.InventorySlot), bind.Sequence, destination, out error),
            EventInteractCommand use => Validate(use.Actor, use.Sequence, GameplayCommandKind.EventInteract, out error)
                && Frame(GameplayCommandKind.EventInteract, new EventInteract(_wireActor.Value, use.Sequence, use.Placement), use.Sequence, destination, out error),
            EventAnswerCommand answer => Validate(answer.Actor, answer.Sequence, GameplayCommandKind.EventAnswer, out error)
                && Frame(GameplayCommandKind.EventAnswer, new EventAnswer(_wireActor.Value, answer.Sequence, answer.Step, answer.Choice), answer.Sequence, destination, out error),
            DialogueChooseCommand choose => Validate(choose.Actor, choose.Sequence, GameplayCommandKind.DialogueChoose, out error)
                && Frame(GameplayCommandKind.DialogueChoose, new DialogueChoose(_wireActor.Value, choose.Sequence, choose.Node, choose.Choice), choose.Sequence, destination, out error),
            _ => Fail(CommandEncodeErrorCode.UnknownCommand, 0, "The value is not a W3-B command contract.", out error),
        };
    }

    private bool EncodeMove(MoveCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.Move, out error))
        {
            return false;
        }

        var message = new Move(
            _wireActor.Value,
            command.Sequence,
            command.Heading,
            (MovementMode)(byte)command.Mode);
        return Frame(GameplayCommandKind.Move, message, command.Sequence, destination, out error);
    }

    private bool EncodeAttack(AttackCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.Attack, out error))
        {
            return false;
        }

        uint target = 0;
        if (!command.Target.IsNone && !TryResolve(command.Target, GameplayCommandKind.Attack, out target, out error))
        {
            return false;
        }

        return Frame(GameplayCommandKind.Attack, new Attack(_wireActor.Value, command.Sequence, target), command.Sequence, destination, out error);
    }

    private bool EncodeUseItem(UseItemCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.UseItem, out error))
        {
            return false;
        }

        return Frame(GameplayCommandKind.UseItem, new UseItem(_wireActor.Value, command.Sequence, command.InventorySlot), command.Sequence, destination, out error);
    }

    private bool EncodeUseHotbar(UseHotbarCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.UseHotbar, out error))
        {
            return false;
        }

        return Frame(GameplayCommandKind.UseHotbar, new UseHotbar(_wireActor.Value, command.Sequence, command.HotbarSlot), command.Sequence, destination, out error);
    }

    private bool EncodeEquip(EquipCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.Equip, out error))
        {
            return false;
        }

        return Frame(GameplayCommandKind.Equip, new Equip(_wireActor.Value, command.Sequence, command.InventorySlot), command.Sequence, destination, out error);
    }

    private bool EncodeUnequip(UnequipCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.Unequip, out error))
        {
            return false;
        }

        return Frame(
            GameplayCommandKind.Unequip,
            new Unequip(_wireActor.Value, command.Sequence, (EquipmentSlot)(byte)command.Slot, command.SlotIndex),
            command.Sequence,
            destination,
            out error);
    }

    private bool EncodeDropItem(DropItemCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.DropItem, out error))
        {
            return false;
        }

        return Frame(
            GameplayCommandKind.DropItem,
            new DropItem(_wireActor.Value, command.Sequence, command.InventorySlot, command.Amount),
            command.Sequence,
            destination,
            out error);
    }

    private bool EncodePickupItem(PickupItemCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.PickupItem, out error))
        {
            return false;
        }

        if (!TryResolve(command.GroundItem, GameplayCommandKind.PickupItem, out uint groundItem, out error))
        {
            return false;
        }

        return Frame(GameplayCommandKind.PickupItem, new PickupItem(_wireActor.Value, command.Sequence, groundItem), command.Sequence, destination, out error);
    }

    private bool EncodeInteract(InteractCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.Interact, out error)
            || !TryResolve(command.Target, GameplayCommandKind.Interact, out uint target, out error))
        {
            return false;
        }

        return Frame(GameplayCommandKind.Interact, new Interact(_wireActor.Value, command.Sequence, target), command.Sequence, destination, out error);
    }

    private bool EncodeShopBuy(ShopBuyCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.ShopBuy, out error))
        {
            return false;
        }

        return Frame(
            GameplayCommandKind.ShopBuy,
            new ShopBuy(_wireActor.Value, command.Sequence, command.Shop.Value, command.Item.Value, command.Amount),
            command.Sequence,
            destination,
            out error);
    }

    private bool EncodeShopSell(ShopSellCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.ShopSell, out error))
        {
            return false;
        }

        return Frame(
            GameplayCommandKind.ShopSell,
            new ShopSell(_wireActor.Value, command.Sequence, command.Shop.Value, command.Item.Value, command.Amount),
            command.Sequence,
            destination,
            out error);
    }

    private bool EncodeChat(ChatCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.Chat, out error))
        {
            return false;
        }

        if (command.Channel == ChatChannel.System)
        {
            return Fail(
                CommandEncodeErrorCode.Unauthorized,
                GameplayCommandIds.MessageId(GameplayCommandKind.Chat),
                "The system chat channel is server-authored and is never sent by a client.",
                out error);
        }

        return Frame(
            GameplayCommandKind.Chat,
            new Chat(
                _wireActor.Value,
                command.Sequence,
                command.Channel,
                command.Message.ToString(),
                command.TargetName.ToString()),
            command.Sequence,
            destination,
            out error);
    }

    private bool EncodeAllocateStat(AllocateStatCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.AllocateStat, out error))
        {
            return false;
        }

        var message = new AllocateStat(
            _wireActor.Value,
            command.Sequence,
            (AttributeKind)(byte)command.Attribute,
            command.StatKey ?? string.Empty);
        return Frame(GameplayCommandKind.AllocateStat, message, command.Sequence, destination, out error);
    }

    private bool EncodeCancelStatus(CancelStatusCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.CancelStatus, out error))
        {
            return false;
        }

        var message = new CancelStatus(_wireActor.Value, command.Sequence, command.StatusId.Value);
        return Frame(GameplayCommandKind.CancelStatus, message, command.Sequence, destination, out error);
    }

    private bool EncodeCastSpell(CastSpellCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.CastSpell, out error))
        {
            return false;
        }

        uint target = 0;
        if (!command.Target.IsNone && !TryResolve(command.Target, GameplayCommandKind.CastSpell, out target, out error))
        {
            return false;
        }

        return Frame(
            GameplayCommandKind.CastSpell,
            new CastSpell(_wireActor.Value, command.Sequence, command.SpellId.Value, target),
            command.Sequence,
            destination,
            out error);
    }

    private bool EncodePartyLeave(PartyLeaveCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.PartyLeave, out error))
        {
            return false;
        }

        return Frame(GameplayCommandKind.PartyLeave, new PartyLeave(_wireActor.Value, command.Sequence), command.Sequence, destination, out error);
    }

    private bool EncodeTradeOffer(TradeOfferCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.TradeOffer, out error))
        {
            return false;
        }

        if (!TryResolve(command.Target, GameplayCommandKind.TradeOffer, out uint target, out error))
        {
            return false;
        }

        return Frame(
            GameplayCommandKind.TradeOffer,
            new TradeOffer(_wireActor.Value, command.Sequence, target, command.InventorySlot, command.Amount),
            command.Sequence,
            destination,
            out error);
    }

    private bool EncodeTradeConfirm(TradeConfirmCommand command, IBufferWriter<byte> destination, out CommandEncodeError error)
    {
        if (!Validate(command.Actor, command.Sequence, GameplayCommandKind.TradeConfirm, out error))
        {
            return false;
        }

        if (!TryResolve(command.Target, GameplayCommandKind.TradeConfirm, out uint target, out error))
        {
            return false;
        }

        return Frame(
            GameplayCommandKind.TradeConfirm,
            new TradeConfirm(_wireActor.Value, command.Sequence, target, command.OfferVersion),
            command.Sequence,
            destination,
            out error);
    }

    private bool EncodeTargetCommand(
        EntityHandle actor,
        uint sequence,
        EntityHandle target,
        GameplayCommandKind kind,
        IBufferWriter<byte> destination,
        out CommandEncodeError error)
    {
        if (!Validate(actor, sequence, kind, out error))
        {
            return false;
        }

        if (!TryResolve(target, kind, out uint wireTarget, out error))
        {
            return false;
        }

        return kind switch
        {
            GameplayCommandKind.PartyInvite => Frame(kind, new PartyInvite(_wireActor.Value, sequence, wireTarget), sequence, destination, out error),
            GameplayCommandKind.PartyAccept => Frame(kind, new PartyAccept(_wireActor.Value, sequence, wireTarget), sequence, destination, out error),
            GameplayCommandKind.TradeInvite => Frame(kind, new TradeInvite(_wireActor.Value, sequence, wireTarget), sequence, destination, out error),
            GameplayCommandKind.TradeCancel => Frame(kind, new TradeCancel(_wireActor.Value, sequence, wireTarget), sequence, destination, out error),
            _ => Fail(CommandEncodeErrorCode.UnknownCommand, 0, "The target command kind is not declared.", out error),
        };
    }

    private bool Validate(EntityHandle actor, uint sequence, GameplayCommandKind kind, out CommandEncodeError error)
    {
        ushort messageId = GameplayCommandIds.MessageId(kind);

        if (actor != _actor)
        {
            error = new CommandEncodeError(
                CommandEncodeErrorCode.ActorMismatch,
                messageId,
                "The command names a different actor than this encoder owns.");
            return false;
        }

        if (sequence == 0 || sequence <= _lastSequence)
        {
            error = new CommandEncodeError(
                CommandEncodeErrorCode.InvalidSequence,
                messageId,
                "The command sequence must be non-zero and strictly greater than the last sent sequence.");
            return false;
        }

        error = default;
        return true;
    }

    private bool TryResolve(EntityHandle handle, GameplayCommandKind kind, out uint wireId, out CommandEncodeError error)
    {
        if (handle == _actor)
        {
            wireId = _wireActor.Value;
            error = default;
            return true;
        }

        if (_resolveTarget is not null && _resolveTarget(handle, out WireEntityId resolved) && !resolved.IsNone)
        {
            wireId = resolved.Value;
            error = default;
            return true;
        }

        wireId = 0;
        error = new CommandEncodeError(
            CommandEncodeErrorCode.TargetUnresolved,
            GameplayCommandIds.MessageId(kind),
            "The target handle has no session-scoped wire alias in the replica.");
        return false;
    }

    private bool Frame<TMessage>(
        GameplayCommandKind kind,
        TMessage message,
        uint sequence,
        IBufferWriter<byte> destination,
        out CommandEncodeError error)
        where TMessage : struct
    {
        ushort messageId = GameplayCommandIds.MessageId(kind);
        var payload = new ArrayBufferWriter<byte>(64);
        try
        {
            if (!MessageRegistry.TryWrite(messageId, message, payload))
            {
                return Fail(
                    CommandEncodeErrorCode.InvalidValue,
                    messageId,
                    "The generated encoder rejected the payload type for message id "
                        + messageId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".",
                    out error);
            }
        }
        catch (ProtocolEncodeException exception)
        {
            return Fail(CommandEncodeErrorCode.InvalidValue, messageId, exception.Message, out error);
        }

        ReadOnlyMemory<byte> bytes = payload.WrittenMemory;
        if (bytes.Length > FrameCodec.GetMaxPayloadLength(GameplayChannels.Commands))
        {
            return Fail(
                CommandEncodeErrorCode.PayloadTooLarge,
                messageId,
                "The command payload exceeds the commands channel limit.",
                out error);
        }

        FrameHeader header = FrameCodec.CreateHeader(messageId, FrameFlags.None, GameplayChannels.Commands, sequence, bytes.Span);
        FrameCodec.Write(destination, header, bytes.Span);
        _lastSequence = sequence;
        error = default;
        return true;
    }

    private static bool TryDescribe(object command, out GameplayCommandKind kind, out uint sequence)
    {
        switch (command)
        {
            case MoveCommand move:
                kind = GameplayCommandKind.Move;
                sequence = move.Sequence;
                return true;
            case AttackCommand attack:
                kind = GameplayCommandKind.Attack;
                sequence = attack.Sequence;
                return true;
            case UseItemCommand useItem:
                kind = GameplayCommandKind.UseItem;
                sequence = useItem.Sequence;
                return true;
            case UseHotbarCommand useHotbar:
                kind = GameplayCommandKind.UseHotbar;
                sequence = useHotbar.Sequence;
                return true;
            case EquipCommand equip:
                kind = GameplayCommandKind.Equip;
                sequence = equip.Sequence;
                return true;
            case UnequipCommand unequip:
                kind = GameplayCommandKind.Unequip;
                sequence = unequip.Sequence;
                return true;
            case DropItemCommand drop:
                kind = GameplayCommandKind.DropItem;
                sequence = drop.Sequence;
                return true;
            case PickupItemCommand pickup:
                kind = GameplayCommandKind.PickupItem;
                sequence = pickup.Sequence;
                return true;
            case ShopBuyCommand buy:
                kind = GameplayCommandKind.ShopBuy;
                sequence = buy.Sequence;
                return true;
            case ShopSellCommand sell:
                kind = GameplayCommandKind.ShopSell;
                sequence = sell.Sequence;
                return true;
            case ChatCommand chat:
                kind = GameplayCommandKind.Chat;
                sequence = chat.Sequence;
                return true;
            case PartyInviteCommand invite:
                kind = GameplayCommandKind.PartyInvite;
                sequence = invite.Sequence;
                return true;
            case PartyAcceptCommand accept:
                kind = GameplayCommandKind.PartyAccept;
                sequence = accept.Sequence;
                return true;
            case PartyLeaveCommand leave:
                kind = GameplayCommandKind.PartyLeave;
                sequence = leave.Sequence;
                return true;
            case TradeInviteCommand invite:
                kind = GameplayCommandKind.TradeInvite;
                sequence = invite.Sequence;
                return true;
            case TradeOfferCommand offer:
                kind = GameplayCommandKind.TradeOffer;
                sequence = offer.Sequence;
                return true;
            case TradeConfirmCommand confirm:
                kind = GameplayCommandKind.TradeConfirm;
                sequence = confirm.Sequence;
                return true;
            case TradeCancelCommand cancel:
                kind = GameplayCommandKind.TradeCancel;
                sequence = cancel.Sequence;
                return true;
            case InteractCommand interact:
                kind = GameplayCommandKind.Interact;
                sequence = interact.Sequence;
                return true;
            case MoveItemCommand move:
                kind = GameplayCommandKind.MoveItem;
                sequence = move.Sequence;
                return true;
            case BindHotbarCommand bind:
                kind = GameplayCommandKind.BindHotbar;
                sequence = bind.Sequence;
                return true;
            case EventInteractCommand use:
                kind = GameplayCommandKind.EventInteract;
                sequence = use.Sequence;
                return true;
            case EventAnswerCommand answer:
                kind = GameplayCommandKind.EventAnswer;
                sequence = answer.Sequence;
                return true;
            case DialogueChooseCommand choose:
                kind = GameplayCommandKind.DialogueChoose;
                sequence = choose.Sequence;
                return true;
            case AllocateStatCommand allocate:
                kind = GameplayCommandKind.AllocateStat;
                sequence = allocate.Sequence;
                return true;
            case CancelStatusCommand cancel:
                kind = GameplayCommandKind.CancelStatus;
                sequence = cancel.Sequence;
                return true;
            case CastSpellCommand cast:
                kind = GameplayCommandKind.CastSpell;
                sequence = cast.Sequence;
                return true;
            case BindSpellCommand bind:
                kind = GameplayCommandKind.BindSpell;
                sequence = bind.Sequence;
                return true;
            default:
                kind = default;
                sequence = 0;
                return false;
        }
    }

    private static bool Fail(
        CommandEncodeErrorCode code,
        ushort messageId,
        string detail,
        out CommandEncodeError error)
    {
        error = new CommandEncodeError(code, messageId, detail);
        return false;
    }
}
