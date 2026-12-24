using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Networking.Commands;
using CryBits.Networking.Messages;
using CryBits.Server.Ingress;
using CryBits.Server.Interest;
using CryBits.Simulation.Buffers;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using ChatChannel = CryBits.Contracts.Commands.ChatChannel;

namespace CryBits.Server.Replication;

/// <summary>
/// Binds the generated gameplay command decoder to the server: actor ownership, reverse alias
/// resolution, and the typed command buffer.
/// </summary>
/// <remarks>
/// <para>
/// ADR-056 makes the binding a server adapter because the protocol package may not reference
/// <c>CryBits.Contracts</c>. This adapter is that binding:
/// </para>
/// <list type="bullet">
/// <item><description>
/// The expected actor is resolved from the session's <see cref="ObserverAliasTable"/> (entity handle to
/// <see cref="WireEntityId"/>), never from the payload. The generated decoder then rejects a payload that
/// names any other actor.
/// </description></item>
/// <item><description>
/// The sequenced decode overload is the only one used, so the payload sequence must equal the enclosing
/// frame sequence. A client cannot acknowledge one sequence and request another.
/// </description></item>
/// <item><description>
/// Every target alias is resolved through the same reverse map. An alias the observer cannot see is an
/// unknown target, which also enforces AOI ownership at the command boundary.
/// </description></item>
/// <item><description>
/// A decode failure becomes a <see cref="CommandValidationException"/> with a stable
/// <see cref="CommandRejectionReason"/>, which ingress converts into a <c>CommandRejectedEvent</c>. The
/// session stays open and the tick continues.
/// </description></item>
/// </list>
/// <para>
/// The decoder is bound once per host by the composition root. It reads the tick-thread interest state,
/// so the command drain and the interest handoff belong to the same tick thread.
/// </para>
/// </remarks>
public sealed class GameplayCommandMessageDecoder : ICommandMessageDecoder
{
    private readonly InterestManager _interest;
    private readonly GeneratedCommandMessageDecoder _decoder;
    private readonly ModuleCommandDecoder? _modules;

    /// <summary>Creates the decoder over the tick's interest manager.</summary>
    /// <param name="interest">The manager that owns the observer alias tables.</param>
    /// <param name="decoder">The generated decoder; the shared instance when omitted.</param>
    /// <param name="modules">The module command decoder, or <see langword="null"/> when the game adds no modules.</param>
    /// <exception cref="ArgumentNullException"><paramref name="interest"/> is <see langword="null"/>.</exception>
    public GameplayCommandMessageDecoder(
        InterestManager interest,
        GeneratedCommandMessageDecoder? decoder = null,
        ModuleCommandDecoder? modules = null)
    {
        _interest = interest ?? throw new ArgumentNullException(nameof(interest));
        _decoder = decoder ?? GeneratedCommandMessageDecoder.Instance;
        _modules = modules;
    }

    /// <summary>
    /// The interest manager whose observer alias tables resolve the acting entity and every target.
    /// </summary>
    /// <remarks>
    /// Exposed so a composition test can assert the decoder and the tick share one manager: two managers
    /// would split alias state, and a command would resolve against an observer the replication step never
    /// registered.
    /// </remarks>
    public InterestManager Interest => _interest;

    /// <inheritdoc />
    /// <exception cref="CommandValidationException">
    /// The frame cannot become a typed command. The ingress converts it into a rejection fact.
    /// </exception>
    public CommandDecodeStatus Decode(in CommandFrame frame, CommandBuffer destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (frame.MessageId == MessageIds.ModuleCommand)
        {
            return DecodeModule(in frame, destination);
        }

        if (!GameplayCommandIds.IsCommand(frame.MessageId))
        {
            return CommandDecodeStatus.UnknownMessage;
        }

        if (!_interest.TryGetObserver(frame.SessionId, out ObserverInterest observer)
            || observer.Zone != frame.Zone)
        {
            throw new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The session has no observer in the zone the command names.");
        }

        if (!observer.Aliases.TryGetAlias(frame.Actor, out WireEntityId actorAlias))
        {
            throw new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The acting entity has no session alias; the command cannot name it.");
        }

        if (!_decoder.TryDecode(
                frame.MessageId,
                frame.Payload.Span,
                actorAlias.Value,
                frame.Sequence,
                out DecodedGameplayCommand decoded,
                out GameplayCommandDecodeError error))
        {
            throw new CommandValidationException(ToReason(error.Code), error.Detail);
        }

        return TryBind(decoded, frame.Actor, observer, destination)
            ? CommandDecodeStatus.Decoded
            : CommandDecodeStatus.MalformedPayload;
    }

    /// <summary>Decodes one module command frame into the zone's typed command buffer.</summary>
    /// <param name="frame">The frame the ingress decoded.</param>
    /// <param name="destination">The buffer the typed command is appended to.</param>
    /// <returns>What the decoder did.</returns>
    private CommandDecodeStatus DecodeModule(in CommandFrame frame, CommandBuffer destination)
    {
        if (_modules is null)
        {
            return CommandDecodeStatus.UnknownMessage;
        }

        if (!_interest.TryGetObserver(frame.SessionId, out ObserverInterest observer)
            || observer.Zone != frame.Zone)
        {
            throw new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The session has no observer in the zone the command names.");
        }

        if (!observer.Aliases.TryGetAlias(frame.Actor, out WireEntityId actorAlias))
        {
            throw new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The acting entity has no session alias; the command cannot name it.");
        }

        if (!MessageRegistry.TryRead(MessageIds.ModuleCommand, frame.Payload.Span, out object? decoded)
            || decoded is not ModuleCommand command)
        {
            return CommandDecodeStatus.MalformedPayload;
        }

        if (command.Actor != actorAlias.Value)
        {
            throw new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The module command named an actor other than the session's character.");
        }

        if (command.Sequence != frame.Sequence)
        {
            throw new CommandValidationException(
                CommandRejectionReason.InvalidSequence,
                "The module command sequence does not match its frame sequence.");
        }

        bool accepted = _modules.TryDecode(
            command.Contract,
            command.Payload.Span,
            frame.Actor,
            command.Sequence,
            handle => observer.Aliases.TryResolve(new WireEntityId(handle.Index), out EntityHandle resolved)
                ? resolved
                : null,
            destination,
            out bool unresolvedTarget);
        if (unresolvedTarget)
        {
            throw new CommandValidationException(
                CommandRejectionReason.UnknownTarget,
                "A module command target alias does not resolve to an entity the session can see.");
        }

        return accepted
            ? CommandDecodeStatus.Decoded
            : CommandDecodeStatus.MalformedPayload;
    }

    /// <summary>
    /// Maps one decoded payload onto the typed command contract and appends it.
    /// </summary>
    /// <param name="decoded">The generated command the wire decoder accepted.</param>
    /// <param name="actor">The zone-local handle of the session's acting entity.</param>
    /// <param name="observer">The observer whose alias table resolves target aliases.</param>
    /// <param name="destination">The buffer the typed command is appended to.</param>
    /// <returns>
    /// <see langword="false"/> when the payload type does not match the decoded kind, which is the one
    /// failure the wire decoder cannot produce and this adapter must therefore still define. The caller
    /// reports it as <see cref="CommandDecodeStatus.MalformedPayload"/>.
    /// </returns>
    /// <exception cref="CommandValidationException">A target alias does not resolve, or a contract guard rejects a value.</exception>
    /// <remarks>
    /// Exposed so a host that decodes a command through another route binds it with exactly the same
    /// mapping instead of duplicating the switch.
    /// </remarks>
    public static bool TryBind(
        in DecodedGameplayCommand decoded,
        EntityHandle actor,
        ObserverInterest observer,
        CommandBuffer destination)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(destination);

        switch (decoded.Kind)
        {
            case GameplayCommandKind.Move when decoded.Payload is Move move:
                destination.Add(new MoveCommand(
                    actor,
                    decoded.Sequence,
                    move.Heading,
                    (MovementMode)(int)move.Mode));
                return true;

            case GameplayCommandKind.Attack when decoded.Payload is Attack attack:
                destination.Add(new AttackCommand(
                    actor,
                    decoded.Sequence,
                    attack.Target == 0 ? EntityHandle.None : Resolve(observer, attack.Target)));
                return true;

            case GameplayCommandKind.UseItem when decoded.Payload is UseItem useItem:
                destination.Add(new UseItemCommand(actor, decoded.Sequence, useItem.InventorySlot));
                return true;

            case GameplayCommandKind.UseHotbar when decoded.Payload is UseHotbar useHotbar:
                destination.Add(new UseHotbarCommand(actor, decoded.Sequence, useHotbar.HotbarSlot));
                return true;

            case GameplayCommandKind.Equip when decoded.Payload is Equip equip:
                destination.Add(new EquipCommand(actor, decoded.Sequence, equip.InventorySlot));
                return true;

            case GameplayCommandKind.Unequip when decoded.Payload is Unequip unequip:
                destination.Add(unequip.SlotIndex == UnequipCommand.NoSlotIndex
                    ? new UnequipCommand(actor, decoded.Sequence, (EquipmentSlot)(int)unequip.Slot)
                    : new UnequipCommand(actor, decoded.Sequence, unequip.SlotIndex));
                return true;

            case GameplayCommandKind.DropItem when decoded.Payload is DropItem drop:
                destination.Add(new DropItemCommand(
                    actor,
                    decoded.Sequence,
                    drop.InventorySlot,
                    drop.Amount));
                return true;

            case GameplayCommandKind.PickupItem when decoded.Payload is PickupItem pickup:
                destination.Add(new PickupItemCommand(
                    actor,
                    decoded.Sequence,
                    Resolve(observer, pickup.GroundItem)));
                return true;

            case GameplayCommandKind.ShopBuy when decoded.Payload is ShopBuy buy:
                destination.Add(new ShopBuyCommand(
                    actor,
                    decoded.Sequence,
                    new ContentId<ShopDefinition>(buy.Shop),
                    new ContentId<ItemDefinition>(buy.Item),
                    buy.Amount));
                return true;

            case GameplayCommandKind.ShopSell when decoded.Payload is ShopSell sell:
                destination.Add(new ShopSellCommand(
                    actor,
                    decoded.Sequence,
                    new ContentId<ShopDefinition>(sell.Shop),
                    new ContentId<ItemDefinition>(sell.Item),
                    sell.Amount));
                return true;

            case GameplayCommandKind.Interact when decoded.Payload is Interact interact:
                destination.Add(new InteractCommand(actor, decoded.Sequence, Resolve(observer, interact.Target)));
                return true;

            case GameplayCommandKind.MoveItem when decoded.Payload is MoveItem move:
                destination.Add(new MoveItemCommand(actor, decoded.Sequence, move.FromSlot, move.ToSlot, move.Amount));
                return true;

            case GameplayCommandKind.BindHotbar when decoded.Payload is BindHotbar bind:
                destination.Add(new BindHotbarCommand(actor, decoded.Sequence, bind.HotbarSlot, bind.InventorySlot));
                return true;

            case GameplayCommandKind.EventInteract when decoded.Payload is EventInteract interact:
                destination.Add(new EventInteractCommand(actor, decoded.Sequence, interact.Placement));
                return true;
            case GameplayCommandKind.EventAnswer when decoded.Payload is EventAnswer answer:
                destination.Add(new EventAnswerCommand(actor, decoded.Sequence, answer.Step, answer.Choice));
                return true;
            case GameplayCommandKind.DialogueChoose when decoded.Payload is DialogueChoose choose:
                destination.Add(new DialogueChooseCommand(actor, decoded.Sequence, choose.Node, choose.Choice));
                return true;

            case GameplayCommandKind.Chat when decoded.Payload is Chat chat:
                destination.Add(new ChatCommand(
                    actor,
                    decoded.Sequence,
                    (ChatChannel)(int)chat.Channel,
                    FixedString256.From(chat.Message),
                    FixedString64.From(chat.TargetName)));
                return true;

            case GameplayCommandKind.PartyInvite when decoded.Payload is PartyInvite invite:
                destination.Add(new PartyInviteCommand(
                    actor,
                    decoded.Sequence,
                    Resolve(observer, invite.Target)));
                return true;

            case GameplayCommandKind.PartyAccept when decoded.Payload is PartyAccept accept:
                destination.Add(new PartyAcceptCommand(
                    actor,
                    decoded.Sequence,
                    Resolve(observer, accept.Leader)));
                return true;

            case GameplayCommandKind.AllocateStat when decoded.Payload is AllocateStat allocate:
                destination.Add(string.IsNullOrEmpty(allocate.Stat)
                    ? new AllocateStatCommand(actor, decoded.Sequence, (AttributeKind)(int)allocate.Attribute)
                    : new AllocateStatCommand(actor, decoded.Sequence, allocate.Stat));
                return true;

            case GameplayCommandKind.CancelStatus when decoded.Payload is CancelStatus cancel:
                destination.Add(new CancelStatusCommand(actor, decoded.Sequence, new ContentId<StatusDefinition>(cancel.StatusId)));
                return true;

            case GameplayCommandKind.CastSpell when decoded.Payload is CastSpell cast:
                destination.Add(new CastSpellCommand(
                    actor,
                    decoded.Sequence,
                    new ContentId<SpellDefinition>(cast.SpellId),
                    cast.Target == 0 ? EntityHandle.None : Resolve(observer, cast.Target)));
                return true;

            case GameplayCommandKind.BindSpell when decoded.Payload is BindSpell bind:
                destination.Add(new BindSpellCommand(
                    actor, decoded.Sequence, bind.HotbarSlot, new ContentId<SpellDefinition>(bind.SpellId)));
                return true;

            case GameplayCommandKind.PartyLeave when decoded.Payload is PartyLeave:
                destination.Add(new PartyLeaveCommand(actor, decoded.Sequence));
                return true;

            case GameplayCommandKind.TradeInvite when decoded.Payload is TradeInvite invite:
                destination.Add(new TradeInviteCommand(
                    actor,
                    decoded.Sequence,
                    Resolve(observer, invite.Target)));
                return true;

            case GameplayCommandKind.TradeOffer when decoded.Payload is TradeOffer offer:
                destination.Add(new TradeOfferCommand(
                    actor,
                    decoded.Sequence,
                    Resolve(observer, offer.Target),
                    offer.InventorySlot,
                    offer.Amount));
                return true;

            case GameplayCommandKind.TradeConfirm when decoded.Payload is TradeConfirm confirm:
                destination.Add(new TradeConfirmCommand(
                    actor,
                    decoded.Sequence,
                    Resolve(observer, confirm.Target),
                    confirm.Version));
                return true;

            case GameplayCommandKind.TradeCancel when decoded.Payload is TradeCancel cancel:
                destination.Add(new TradeCancelCommand(
                    actor,
                    decoded.Sequence,
                    Resolve(observer, cancel.Target)));
                return true;

            default:
                return false;
        }
    }

    /// <summary>Resolves one wire target alias to the zone-local entity handle.</summary>
    /// <param name="observer">The observer whose alias table is the authority.</param>
    /// <param name="alias">The session-scoped target alias.</param>
    /// <returns>The entity handle bound to the alias.</returns>
    /// <exception cref="CommandValidationException">The alias names no entity the observer can see.</exception>
    private static EntityHandle Resolve(ObserverInterest observer, uint alias)
    {
        var id = new WireEntityId(alias);
        if (!observer.Aliases.TryResolve(id, out EntityHandle handle))
        {
            throw new CommandValidationException(
                CommandRejectionReason.UnknownTarget,
                "The target alias " + id + " does not resolve to an entity the session can see.");
        }

        return handle;
    }

    /// <summary>Maps a generated decode failure onto a stable rejection reason.</summary>
    /// <param name="code">The generated failure classification.</param>
    /// <returns>The rejection reason ingress reports.</returns>
    private static CommandRejectionReason ToReason(GameplayCommandDecodeErrorCode code) => code switch
    {
        GameplayCommandDecodeErrorCode.ActorMismatch => CommandRejectionReason.Unauthorized,
        GameplayCommandDecodeErrorCode.Unauthorized => CommandRejectionReason.Unauthorized,
        GameplayCommandDecodeErrorCode.ZeroSequence => CommandRejectionReason.InvalidSequence,
        GameplayCommandDecodeErrorCode.SequenceMismatch => CommandRejectionReason.InvalidSequence,
        GameplayCommandDecodeErrorCode.OutOfRange => CommandRejectionReason.OutOfRange,
        _ => CommandRejectionReason.InvalidMessage,
    };
}
