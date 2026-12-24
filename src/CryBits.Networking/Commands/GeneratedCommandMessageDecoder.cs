using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Commands;

/// <summary>
/// Decodes a generated gameplay command payload and validates the fields the
/// server must never trust.
/// </summary>
/// <remarks>
/// <para>
/// The decoder is the only place a wire payload becomes a command-shaped value.
/// It reads the generated <see cref="MessageRegistry"/> codec, so there is no
/// hand-written wire layout, validates the session actor, the non-zero sequence,
/// and the per-command bounds, and returns a structured
/// <see cref="GameplayCommandDecodeError"/> for every failure. It never throws
/// for untrusted input.
/// </para>
/// <para>
/// The result carries the generated typed payload, not a
/// <c>CryBits.Contracts</c> command: the protocol layer may not
/// reference the simulation contracts. The server ingress adapter maps the
/// payload onto the typed command after ownership and visibility checks.
/// </para>
/// <para>
/// The W7-D adapter must call the overload that receives the frame header
/// sequence. It must also derive the expected actor alias from a server-owned
/// reverse <c>EntityKey</c>/<c>EntityHandle</c> to <c>WireEntityId</c> lookup,
/// never from the payload itself. A payload sequence that differs from the frame
/// sequence is rejected with
/// <see cref="GameplayCommandDecodeErrorCode.SequenceMismatch"/>.
/// </para>
/// </remarks>
public sealed class GeneratedCommandMessageDecoder
{
    /// <summary>The shared, stateless decoder instance.</summary>
    public static GeneratedCommandMessageDecoder Instance { get; } = new();

    /// <summary>Decodes one generated command payload.</summary>
    /// <param name="messageId">Stable wire id of the command message.</param>
    /// <param name="payload">Payload bytes, exactly as framed.</param>
    /// <param name="expectedActor">
    /// The actor alias resolved from the session; a payload naming any other
    /// actor is rejected.
    /// </param>
    /// <param name="command">Decoded command when the method returns <see langword="true"/>.</param>
    /// <param name="error">Structured failure when the method returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the command decoded and validated.</returns>
    public bool TryDecode(
        ushort messageId,
        ReadOnlySpan<byte> payload,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        return TryDecodeCore(messageId, payload, expectedActor, out command, out error);
    }

    /// <summary>Decodes one command and enforces the frame sequence invariant.</summary>
    /// <param name="messageId">Stable wire id of the command message.</param>
    /// <param name="payload">Payload bytes, exactly as framed.</param>
    /// <param name="expectedActor">
    /// The actor alias resolved by a server-owned reverse entity lookup.
    /// </param>
    /// <param name="frameSequence">The sequence carried by the enclosing frame header.</param>
    /// <param name="command">Decoded command when the method returns <see langword="true"/>.</param>
    /// <param name="error">Structured failure when the method returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the command decoded and both invariants hold.</returns>
    public bool TryDecode(
        ushort messageId,
        ReadOnlySpan<byte> payload,
        uint expectedActor,
        uint frameSequence,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (!TryDecodeCore(messageId, payload, expectedActor, out command, out error))
        {
            return false;
        }

        if (command.Sequence != frameSequence)
        {
            return Fail(
                GameplayCommandDecodeErrorCode.SequenceMismatch,
                "The payload sequence " + command.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " does not match the frame sequence " + frameSequence.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".",
                out command,
                out error);
        }

        return true;
    }

    private static bool TryDecodeCore(
        ushort messageId,
        ReadOnlySpan<byte> payload,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (!GameplayCommandIds.TryGetKind(messageId, out GameplayCommandKind kind))
        {
            return Fail(
                GameplayCommandDecodeErrorCode.UnknownMessageId,
                "Message id " + messageId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is not a gameplay command.",
                out command,
                out error);
        }

        if (!MessageRegistry.TryRead(messageId, payload, out object? decoded, out ProtocolDecodeError decodeError))
        {
            GameplayCommandDecodeErrorCode code = decodeError.Code == ProtocolDecodeErrorCode.UnknownMessageId
                ? GameplayCommandDecodeErrorCode.UnknownMessageId
                : GameplayCommandDecodeErrorCode.MalformedPayload;
            return Fail(code, decodeError.Detail ?? "The command payload is malformed.", out command, out error);
        }

        return kind switch
        {
            GameplayCommandKind.Move => ValidateMove(decoded, expectedActor, out command, out error),
            GameplayCommandKind.Attack => ValidateAttack(decoded, expectedActor, out command, out error),
            GameplayCommandKind.UseItem => ValidateUseItem(decoded, expectedActor, out command, out error),
            GameplayCommandKind.UseHotbar => ValidateUseHotbar(decoded, expectedActor, out command, out error),
            GameplayCommandKind.Equip => ValidateEquip(decoded, expectedActor, out command, out error),
            GameplayCommandKind.Unequip => ValidateUnequip(decoded, expectedActor, out command, out error),
            GameplayCommandKind.DropItem => ValidateDropItem(decoded, expectedActor, out command, out error),
            GameplayCommandKind.PickupItem => ValidatePickupItem(decoded, expectedActor, out command, out error),
            GameplayCommandKind.ShopBuy => ValidateShopBuy(decoded, expectedActor, out command, out error),
            GameplayCommandKind.ShopSell => ValidateShopSell(decoded, expectedActor, out command, out error),
            GameplayCommandKind.Chat => ValidateChat(decoded, expectedActor, out command, out error),
            GameplayCommandKind.PartyInvite => ValidateTargetCommand(decoded, kind, expectedActor, out command, out error),
            GameplayCommandKind.PartyAccept => ValidateTargetCommand(decoded, kind, expectedActor, out command, out error),
            GameplayCommandKind.PartyLeave => ValidatePartyLeave(decoded, expectedActor, out command, out error),
            GameplayCommandKind.TradeInvite => ValidateTargetCommand(decoded, kind, expectedActor, out command, out error),
            GameplayCommandKind.TradeOffer => ValidateTradeOffer(decoded, expectedActor, out command, out error),
            GameplayCommandKind.TradeConfirm => ValidateTargetCommand(decoded, kind, expectedActor, out command, out error),
            GameplayCommandKind.TradeCancel => ValidateTargetCommand(decoded, kind, expectedActor, out command, out error),
            GameplayCommandKind.Interact => ValidateTargetCommand(decoded, kind, expectedActor, out command, out error),
            GameplayCommandKind.MoveItem => ValidateMoveItem(decoded, expectedActor, out command, out error),
            GameplayCommandKind.BindHotbar => ValidateBindHotbar(decoded, expectedActor, out command, out error),
            GameplayCommandKind.DialogueChoose => ValidateDialogueChoose(decoded, expectedActor, out command, out error),
            GameplayCommandKind.EventInteract => ValidateEventInteract(decoded, expectedActor, out command, out error),
            GameplayCommandKind.EventAnswer => ValidateEventAnswer(decoded, expectedActor, out command, out error),
            GameplayCommandKind.AllocateStat => ValidateAllocateStat(decoded, expectedActor, out command, out error),
            GameplayCommandKind.CancelStatus => ValidateCancelStatus(decoded, expectedActor, out command, out error),
            GameplayCommandKind.CastSpell => ValidateCastSpell(decoded, expectedActor, out command, out error),
            GameplayCommandKind.BindSpell => ValidateBindSpell(decoded, expectedActor, out command, out error),
            _ => Fail(
                GameplayCommandDecodeErrorCode.UnknownMessageId,
                "The command kind is not declared by the gameplay schema.",
                out command,
                out error),
        };
    }

    private static bool ValidateCancelStatus(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not CancelStatus cancel)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(cancel.Actor, cancel.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (cancel.StatusId == Guid.Empty)
        {
            return Fail(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "CancelStatus requires a non-empty status identity.",
                out command,
                out error);
        }

        return Succeed(GameplayCommandKind.CancelStatus, cancel.Actor, cancel.Sequence, cancel, out command, out error);
    }

    private static bool ValidateCastSpell(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not CastSpell cast)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(cast.Actor, cast.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (cast.SpellId == Guid.Empty)
        {
            return Fail(GameplayCommandDecodeErrorCode.OutOfRange, "CastSpell requires a spell identity.", out command, out error);
        }

        return Succeed(GameplayCommandKind.CastSpell, cast.Actor, cast.Sequence, cast, out command, out error);
    }

    private static bool ValidateBindSpell(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not BindSpell bind)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(bind.Actor, bind.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (!ValidateSlot(bind.HotbarSlot, "hotbar_slot", out error))
        {
            command = default;
            return false;
        }

        if (bind.SpellId == Guid.Empty)
        {
            return Fail(GameplayCommandDecodeErrorCode.OutOfRange, "BindSpell requires a spell identity.", out command, out error);
        }

        return Succeed(GameplayCommandKind.BindSpell, bind.Actor, bind.Sequence, bind, out command, out error);
    }

    private static bool ValidateMove(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not Move move)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(move.Actor, move.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (move.Heading > 64)
        {
            return Fail(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "A movement heading is between 0 and 64.",
                out command,
                out error);
        }

        return Succeed(GameplayCommandKind.Move, move.Actor, move.Sequence, move, out command, out error);
    }

    private static bool ValidateAttack(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not Attack attack)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(attack.Actor, attack.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (attack.Target != 0 && !ValidateTarget(attack.Target, "attack", out error))
        {
            command = default;
            return false;
        }

        return Succeed(GameplayCommandKind.Attack, attack.Actor, attack.Sequence, attack, out command, out error);
    }

    private static bool ValidateUseItem(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not UseItem use)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(use.Actor, use.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        return ValidateSlot(use.InventorySlot, "inventory_slot", out error)
            ? Succeed(GameplayCommandKind.UseItem, use.Actor, use.Sequence, use, out command, out error)
            : Failure(out command);
    }

    private static bool ValidateUseHotbar(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not UseHotbar use)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(use.Actor, use.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        return ValidateSlot(use.HotbarSlot, "hotbar_slot", out error)
            ? Succeed(GameplayCommandKind.UseHotbar, use.Actor, use.Sequence, use, out command, out error)
            : Failure(out command);
    }

    private static bool ValidateEquip(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not Equip equip)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(equip.Actor, equip.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        return ValidateSlot(equip.InventorySlot, "inventory_slot", out error)
            ? Succeed(GameplayCommandKind.Equip, equip.Actor, equip.Sequence, equip, out command, out error)
            : Failure(out command);
    }

    private static bool ValidateUnequip(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not Unequip unequip)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(unequip.Actor, unequip.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (unequip.SlotIndex < UnequipCommand.NoSlotIndex
            || unequip.SlotIndex >= CryBits.Contracts.Components.EquipmentState.Capacity)
        {
            return Fail(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "The unequip slot index must be -1 or a valid equipment slot index.",
                out command,
                out error);
        }

        return Succeed(GameplayCommandKind.Unequip, unequip.Actor, unequip.Sequence, unequip, out command, out error);
    }

    private static bool ValidateDropItem(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not DropItem drop)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(drop.Actor, drop.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (!ValidateSlot(drop.InventorySlot, "inventory_slot", out error))
        {
            command = default;
            return false;
        }

        return ValidateAmount(drop.Amount, "amount", out error)
            ? Succeed(GameplayCommandKind.DropItem, drop.Actor, drop.Sequence, drop, out command, out error)
            : Failure(out command);
    }

    private static bool ValidatePickupItem(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not PickupItem pickup)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(pickup.Actor, pickup.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (!ValidateTarget(pickup.GroundItem, "ground item", out error))
        {
            command = default;
            return false;
        }

        return Succeed(GameplayCommandKind.PickupItem, pickup.Actor, pickup.Sequence, pickup, out command, out error);
    }

    private static bool ValidateShopBuy(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not ShopBuy buy)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(buy.Actor, buy.Sequence, expectedActor, out error)
            || !ValidateContent(buy.Shop, "shop", out error)
            || !ValidateContent(buy.Item, "item", out error)
            || !ValidateAmount(buy.Amount, "amount", out error))
        {
            command = default;
            return false;
        }

        return Succeed(GameplayCommandKind.ShopBuy, buy.Actor, buy.Sequence, buy, out command, out error);
    }

    private static bool ValidateShopSell(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not ShopSell sell)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(sell.Actor, sell.Sequence, expectedActor, out error)
            || !ValidateContent(sell.Shop, "shop", out error)
            || !ValidateContent(sell.Item, "item", out error)
            || !ValidateAmount(sell.Amount, "amount", out error))
        {
            command = default;
            return false;
        }

        return Succeed(GameplayCommandKind.ShopSell, sell.Actor, sell.Sequence, sell, out command, out error);
    }

    private static bool ValidateChat(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not Chat chat)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(chat.Actor, chat.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (chat.Channel == ChatChannel.System)
        {
            return Fail(
                GameplayCommandDecodeErrorCode.Unauthorized,
                "The system chat channel is server-authored and is never accepted from a client.",
                out command,
                out error);
        }

        return Succeed(GameplayCommandKind.Chat, chat.Actor, chat.Sequence, chat, out command, out error);
    }

    private static bool ValidatePartyLeave(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not PartyLeave leave)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(leave.Actor, leave.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        return Succeed(GameplayCommandKind.PartyLeave, leave.Actor, leave.Sequence, leave, out command, out error);
    }

    private static bool ValidateMoveItem(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not MoveItem move)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(move.Actor, move.Sequence, expectedActor, out error)
            || !ValidateSlot(move.FromSlot, "from_slot", out error)
            || !ValidateSlot(move.ToSlot, "to_slot", out error)
            || !ValidateAmount(move.Amount, "amount", out error))
        {
            command = default;
            return false;
        }

        return Succeed(GameplayCommandKind.MoveItem, move.Actor, move.Sequence, move, out command, out error);
    }

    private static bool ValidateBindHotbar(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not BindHotbar bind)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(bind.Actor, bind.Sequence, expectedActor, out error)
            || !ValidateSlot(bind.HotbarSlot, "hotbar_slot", out error)
            || (bind.InventorySlot != -1 && !ValidateSlot(bind.InventorySlot, "inventory_slot", out error)))
        {
            command = default;
            return false;
        }

        return Succeed(GameplayCommandKind.BindHotbar, bind.Actor, bind.Sequence, bind, out command, out error);
    }

    private static bool ValidateDialogueChoose(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not DialogueChoose choose)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(choose.Actor, choose.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (choose.Node < 0 || choose.Choice < -1)
        {
            return Fail(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "A dialogue node must be non-negative and a choice must be -1 or a non-negative index.",
                out command,
                out error);
        }

        return Succeed(
            GameplayCommandKind.DialogueChoose,
            choose.Actor,
            choose.Sequence,
            choose,
            out command,
            out error);
    }

    private static bool ValidateEventInteract(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not EventInteract interact)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(interact.Actor, interact.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (interact.Placement < 0)
        {
            return Fail(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "An event index must be non-negative.",
                out command,
                out error);
        }

        return Succeed(
            GameplayCommandKind.EventInteract,
            interact.Actor,
            interact.Sequence,
            interact,
            out command,
            out error);
    }

    private static bool ValidateEventAnswer(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not EventAnswer answer)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(answer.Actor, answer.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (answer.Step < 0 || answer.Choice < -1)
        {
            return Fail(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "An event step must be non-negative and a choice must be -1 or a non-negative index.",
                out command,
                out error);
        }

        return Succeed(
            GameplayCommandKind.EventAnswer,
            answer.Actor,
            answer.Sequence,
            answer,
            out command,
            out error);
    }

    private static bool ValidateAllocateStat(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not AllocateStat allocate)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(allocate.Actor, allocate.Sequence, expectedActor, out error))
        {
            command = default;
            return false;
        }

        if (string.IsNullOrEmpty(allocate.Stat))
        {
            if (!Enum.IsDefined(allocate.Attribute))
            {
                return Fail(
                    GameplayCommandDecodeErrorCode.OutOfRange,
                    "The attribute is not declared.",
                    out command,
                    out error);
            }
        }
        else if (allocate.Stat.Length > AllocateStatCommand.MaxStatKeyLength)
        {
            return Fail(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "The stat key is too long.",
                out command,
                out error);
        }

        return Succeed(GameplayCommandKind.AllocateStat, allocate.Actor, allocate.Sequence, allocate, out command, out error);
    }

    private static bool ValidateTradeOffer(
        object? decoded,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        if (decoded is not TradeOffer offer)
        {
            return WrongPayload(out command, out error);
        }

        if (!ValidateIdentity(offer.Actor, offer.Sequence, expectedActor, out error)
            || !ValidateTarget(offer.Target, "trade partner", out error)
            || !ValidateSlot(offer.InventorySlot, "inventory_slot", out error)
            || !ValidateAmount(offer.Amount, "amount", out error))
        {
            command = default;
            return false;
        }

        return Succeed(GameplayCommandKind.TradeOffer, offer.Actor, offer.Sequence, offer, out command, out error);
    }

    private static bool ValidateTargetCommand(
        object? decoded,
        GameplayCommandKind kind,
        uint expectedActor,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        switch (kind)
        {
            case GameplayCommandKind.Interact when decoded is Interact interact:
                if (!ValidateIdentity(interact.Actor, interact.Sequence, expectedActor, out error)
                    || !ValidateTarget(interact.Target, "interaction target", out error))
                {
                    command = default;
                    return false;
                }

                return Succeed(kind, interact.Actor, interact.Sequence, interact, out command, out error);

            case GameplayCommandKind.PartyInvite when decoded is PartyInvite invite:
                if (!ValidateIdentity(invite.Actor, invite.Sequence, expectedActor, out error)
                    || !ValidateTarget(invite.Target, "party target", out error))
                {
                    command = default;
                    return false;
                }

                return Succeed(kind, invite.Actor, invite.Sequence, invite, out command, out error);

            case GameplayCommandKind.PartyAccept when decoded is PartyAccept accept:
                if (!ValidateIdentity(accept.Actor, accept.Sequence, expectedActor, out error)
                    || !ValidateTarget(accept.Leader, "party leader", out error))
                {
                    command = default;
                    return false;
                }

                return Succeed(kind, accept.Actor, accept.Sequence, accept, out command, out error);

            case GameplayCommandKind.TradeInvite when decoded is TradeInvite invite:
                if (!ValidateIdentity(invite.Actor, invite.Sequence, expectedActor, out error)
                    || !ValidateTarget(invite.Target, "trade target", out error))
                {
                    command = default;
                    return false;
                }

                return Succeed(kind, invite.Actor, invite.Sequence, invite, out command, out error);

            case GameplayCommandKind.TradeConfirm when decoded is TradeConfirm confirm:
                if (!ValidateIdentity(confirm.Actor, confirm.Sequence, expectedActor, out error)
                    || !ValidateTarget(confirm.Target, "trade partner", out error))
                {
                    command = default;
                    return false;
                }

                if (confirm.Version < TradeConfirmCommand.CurrentOfferVersion)
                {
                    return Fail(
                        GameplayCommandDecodeErrorCode.OutOfRange,
                        "The trade confirm offer version must be -1 or a non-negative offer version.",
                        out command,
                        out error);
                }

                return Succeed(kind, confirm.Actor, confirm.Sequence, confirm, out command, out error);

            case GameplayCommandKind.TradeCancel when decoded is TradeCancel cancel:
                if (!ValidateIdentity(cancel.Actor, cancel.Sequence, expectedActor, out error)
                    || !ValidateTarget(cancel.Target, "trade partner", out error))
                {
                    command = default;
                    return false;
                }

                return Succeed(kind, cancel.Actor, cancel.Sequence, cancel, out command, out error);

            default:
                return WrongPayload(out command, out error);
        }
    }

    private static bool ValidateIdentity(
        uint actor,
        uint sequence,
        uint expectedActor,
        out GameplayCommandDecodeError error)
    {
        if (actor != expectedActor)
        {
            error = new GameplayCommandDecodeError(
                GameplayCommandDecodeErrorCode.ActorMismatch,
                "The command names actor alias " + actor.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " but the session actor is " + expectedActor.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
            return false;
        }

        if (sequence == 0)
        {
            error = new GameplayCommandDecodeError(
                GameplayCommandDecodeErrorCode.ZeroSequence,
                "The command sequence must be non-zero; zero is reserved for system commands.");
            return false;
        }

        error = default;
        return true;
    }

    private static bool ValidateTarget(uint target, string field, out GameplayCommandDecodeError error)
    {
        if (target == WireEntityId.None.Value)
        {
            error = new GameplayCommandDecodeError(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "The " + field + " alias must name a real entity.");
            return false;
        }

        error = default;
        return true;
    }

    private static bool ValidateSlot(int slot, string field, out GameplayCommandDecodeError error)
    {
        if (slot < 0)
        {
            error = new GameplayCommandDecodeError(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "The " + field + " must be non-negative.");
            return false;
        }

        error = default;
        return true;
    }

    private static bool ValidateAmount(int amount, string field, out GameplayCommandDecodeError error)
    {
        if (amount <= 0)
        {
            error = new GameplayCommandDecodeError(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "The " + field + " must be positive.");
            return false;
        }

        error = default;
        return true;
    }

    private static bool ValidateContent(Guid content, string field, out GameplayCommandDecodeError error)
    {
        if (content == Guid.Empty)
        {
            error = new GameplayCommandDecodeError(
                GameplayCommandDecodeErrorCode.OutOfRange,
                "The " + field + " identity must not be empty.");
            return false;
        }

        error = default;
        return true;
    }

    private static bool Succeed(
        GameplayCommandKind kind,
        uint actor,
        uint sequence,
        object payload,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        command = new DecodedGameplayCommand(kind, actor, sequence, payload);
        error = default;
        return true;
    }

    private static bool WrongPayload(
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        return Fail(
            GameplayCommandDecodeErrorCode.MalformedPayload,
            "The decoded payload does not match the declared gameplay command type.",
            out command,
            out error);
    }

    private static bool Failure(out DecodedGameplayCommand command)
    {
        command = default;
        return false;
    }

    private static bool Fail(
        GameplayCommandDecodeErrorCode code,
        string detail,
        out DecodedGameplayCommand command,
        out GameplayCommandDecodeError error)
    {
        command = default;
        error = new GameplayCommandDecodeError(code, detail);
        return false;
    }
}
