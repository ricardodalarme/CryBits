using System.Collections.Immutable;
using CryBits.Contracts;
using CryBits.Contracts.Commands;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Core.Ids;
using CryBits.Networking.Commands;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Interest;
using CryBits.Server.Sessions;
using CryBits.Contracts.Events;
using ChatChannel = CryBits.Contracts.Commands.ChatChannel;
using PartyChange = CryBits.Contracts.Events.PartyChangeKind;

namespace CryBits.Server.Replication;

/// <summary>
/// Maps typed W3-B simulation events onto generated gameplay event payloads and frames them for one
/// observer.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="GameplayEventSender"/> is payload-only and <see cref="SessionFrames"/> owns the single
/// per-channel sequence counter. This type is the missing server half of ADR-056: it resolves the
/// session-scoped aliases an event payload carries, calls the generated encoder, and frames the bytes
/// through <see cref="ISessionFrames.SendAsync(ushort, MessageChannel, ReadOnlyMemory{byte}, CancellationToken)"/>.
/// It owns no counter and never writes a frame header itself, so control, command, and replication
/// traffic cannot drift onto independent sequence lanes.
/// </para>
/// <para>
/// Handle-addressed facts name entities by alias, never by handle or durable key. The emitter resolves
/// each handle through the observer's alias table and skips a fact whose subject is not visible rather
/// than encoding a foreign alias: a client must never be told about an entity it cannot resolve. The skip
/// is counted in <see cref="SkippedEventCount"/> so the replication metrics can see it.
/// </para>
/// <para>
/// Party and trade facts are the exception: <see cref="PartyRosterEvent"/>, <see cref="TradeUpdatedEvent"/>,
/// and <see cref="TradeCommittedEvent"/> intentionally carry durable keys, because a roster, trade
/// session, or committed trade can outlive the zone alias table that named it on the wire. Those facts
/// fail closed here when the observer's character is not an addressed participant; the caller offers a
/// <see cref="PartyChangedEvent"/> only to its entitled member and filters trade facts by key before
/// framing. A <see cref="TradeCommittedEvent"/> resolves its participant handles only for the wire
/// aliases, after the participant gate has passed.
/// </para>
/// <para>
/// <b>Chat audience.</b> The generated <c>ChatMessage</c> carries a session alias, a channel, the text, and
/// the tick; it carries no display name and no durable key. A global or trade line from a sender the
/// observer cannot see therefore has no alias to put on the wire and is skipped, and
/// <see cref="SkippedEventCount"/> records it. This is a deliberate, pinned limitation: cross-AOI chat
/// needs the sender's display name (or <c>EntityKey</c>) in the payload, which is a W5-H schema decision,
/// with W7-D deciding which observers receive the line. Until then W7-D routes chat only among observers
/// that can resolve the sender.
/// </para>
/// <para>
/// <b>Zone scope.</b> A <see cref="ChatChannel.Global"/> line is delivered only to the observers of the
/// zone that emitted it, because the fan-out is per zone. The contract's channel wording describes the
/// eventual audience; cross-zone global chat is a W7-I gap and is not implemented here.
/// </para>
/// <para>
/// A <b>private</b> line is addressed to exactly one durable character (<see cref="ChatMessageEvent.Target"/>).
/// The emitter delivers it only to that character's observer, plus the sender's own echo, and never to a
/// bystander that happens to resolve the alias: routing a whisper by area of interest would broadcast it to
/// everyone nearby. An emitter built without a character key is fail-closed: every addressed line is skipped,
/// because such an observer cannot be the recipient. The keyless guard runs before the target comparison, so
/// an empty target can never satisfy it by matching the empty key.
/// </para>
/// <para>
/// A <b>party</b> or <b>trade</b> line is also addressed, but the fact carries no resolved audience for
/// either channel. Until W7-I/W7-K supply the party membership and the trade participants to the delivery
/// path, the emitter fails closed and delivers such a line to the sender's own echo only; broadcasting it
/// to the zone observers would leak a private audience to bystanders.
/// </para>
/// <para>
/// Emission is per observer. A broadcast (a local chat line, a party change) is the caller's fan-out over
/// the observers that should receive it; this type never reaches into a session manager.
/// </para>
/// </remarks>
public sealed class GameplayEventEmitter
{
    private readonly ISessionFrames _frames;
    private readonly ObserverInterest _observer;
    private readonly GameplayEventSender _sender;
    private readonly EntityKey _characterKey;

    /// <summary>Creates the emitter for one observer.</summary>
    /// <param name="frames">The session seam that frames the payload and owns the sequences.</param>
    /// <param name="observer">The observer whose alias table resolves the payload aliases.</param>
    /// <param name="sender">The generated payload encoder; the shared instance when omitted.</param>
    /// <param name="characterKey">
    /// The durable character the observer plays, or <see cref="EntityKey.Empty"/> when unknown. A private chat
    /// fact is delivered only to this key (and to the sender's own echo), so an unknown key is fail-closed.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public GameplayEventEmitter(
        ISessionFrames frames,
        ObserverInterest observer,
        GameplayEventSender? sender = null,
        EntityKey characterKey = default)
    {
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _observer = observer ?? throw new ArgumentNullException(nameof(observer));
        _sender = sender ?? GameplayEventSender.Instance;
        _characterKey = characterKey;
    }

    /// <summary>Emits one module event envelope for this observer.</summary>
    /// <param name="message">The module event payload.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitModuleAsync(ModuleEvent message, CancellationToken cancellationToken = default) =>
        EmitMessageAsync(MessageIds.ModuleEvent, message, cancellationToken);

    /// <summary>Emits the marks of this observer's map.</summary>
    /// <param name="message">Marks already chosen for this observer.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the message was framed.</returns>
    public ValueTask<bool> EmitMapMarksAsync(MapMarks message, CancellationToken cancellationToken = default) =>
        EmitMessageAsync(MessageIds.MapMarks, message, cancellationToken);

    /// <summary>Emits what this observer has explored of its map.</summary>
    /// <param name="message">Chunks of the observer's own character.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the message was framed.</returns>
    public ValueTask<bool> EmitMapExploredAsync(MapExplored message, CancellationToken cancellationToken = default) =>
        EmitMessageAsync(MessageIds.MapExplored, message, cancellationToken);

    private async ValueTask<bool> EmitMessageAsync(ushort messageId, object message, CancellationToken cancellationToken)
    {
        var payload = new System.Buffers.ArrayBufferWriter<byte>(64);
        try
        {
            if (!MessageRegistry.TryWrite(messageId, message, payload)
                || payload.WrittenCount > FrameCodec.GetMaxPayloadLength(MessageChannel.Control))
            {
                SkippedEventCount++;
                return false;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            SkippedEventCount++;
            return false;
        }

        await _frames.SendAsync(
                messageId,
                MessageChannel.Control,
                payload.WrittenMemory,
                cancellationToken)
            .ConfigureAwait(false);

        EmittedEventCount++;
        return true;
    }

    /// <summary>The number of events skipped because the observer cannot resolve their subject.</summary>
    public int SkippedEventCount { get; private set; }

    /// <summary>The number of events framed.</summary>
    public int EmittedEventCount { get; private set; }

    /// <summary>Emits one accepted chat line.</summary>
    /// <param name="fact">The chat fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    /// <remarks>
    /// A private line is delivered only to its addressee and to the sender's own echo. Routing it by area of
    /// interest would broadcast a whisper to every observer that can resolve the sender's alias, which is the
    /// privacy boundary this method enforces. A private line whose addressee did not resolve is still treated
    /// as addressed, so it can only reach the sender's echo.
    /// <para>
    /// A party or trade line is addressed as well, but the fact does not yet carry the audience
    /// (W7-I/W7-K own that gap), so only the sender's echo is delivered. Until then neither channel may be
    /// fanned out by area of interest.
    /// </para>
    /// </remarks>
    public ValueTask<bool> EmitAsync(in ChatMessageEvent fact, CancellationToken cancellationToken = default)
    {
        // A private line is addressed even when the target key did not resolve: an unresolved addressee must
        // never turn into a broadcast, so the channel alone is enough to restrict delivery to the echo. A
        // party or trade line is addressed too, but its audience is not in the fact yet, so it falls back to
        // the echo until W7-I/W7-K deliver the members and participants.
        var addressed = fact.HasTarget
            || fact.Channel is ChatChannel.Private or ChatChannel.Party or ChatChannel.Trade;

        if (addressed && fact.Sender != _observer.LocalPlayerHandle)
        {
            // Fail closed: a keyless emitter cannot prove it is the addressee, so it must not accept an
            // addressed fact. The empty-key guard has to run before the comparison, or an empty target would
            // compare equal to the empty character key and let a private fact through.
            if (_characterKey.IsEmpty || !fact.Target.Equals(_characterKey))
            {
                return Skipped();
            }
        }

        if (!TryResolve(fact.Sender, out WireEntityId sender))
        {
            return Skipped();
        }

        var payload = new ChatMessage(
            sender.Value,
            (ChatChannel)(int)fact.Channel,
            fact.Message.ToString(),
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.ChatMessage, payload, cancellationToken);
    }

    /// <summary>Emits one damage fact.</summary>
    /// <param name="fact">The damage fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in DamageDealtEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Attacker, out WireEntityId attacker)
            || !TryResolve(fact.Victim, out WireEntityId victim))
        {
            return Skipped();
        }

        var payload = new DamageDealt(
            attacker.Value,
            victim.Value,
            fact.Amount,
            fact.Critical,
            (ulong)fact.Tick.Value,
            fact.Outcome,
            fact.ShieldAbsorbed,
            fact.Source);

        return EmitAsync(GameplayEventKind.DamageDealt, payload, cancellationToken);
    }

    /// <summary>Emits one event cue.</summary>
    /// <param name="fact">The fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns>Whether the fact was queued.</returns>
    public ValueTask<bool> EmitAsync(in EventCueEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var values = new string[fact.Values.Count];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = fact.Values[index].ToString();
        }

        var payload = new EventCue(
            entity.Value,
            fact.Event.Value,
            fact.Page,
            fact.Step,
            (ulong)fact.Tick.Value,
            string.Join(EventCue.Separator, values));
        return EmitAsync(GameplayEventKind.EventCue, payload, cancellationToken);
    }

    /// <summary>Emits one visual cue.</summary>
    /// <param name="fact">The fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns>Whether the fact was queued.</returns>
    /// <remarks>
    /// The place is always sent, because the cue can arrive before the character or after it left. An observer
    /// that cannot see the character is told only when the place is inside its view.
    /// </remarks>
    public ValueTask<bool> EmitAsync(in VisualCueEvent fact, CancellationToken cancellationToken = default)
    {
        if (!Shows(fact))
        {
            return Skipped();
        }

        _ = TryResolve(fact.Entity, out WireEntityId entity);
        // Someone the observer cannot see is not named, so nothing tells where they are.
        var from = !fact.Source.IsNone && TryResolve(fact.Source, out WireEntityId source) ? source.Value : 0;
        var payload = new VisualCue(entity.Value, fact.Visual.Value, fact.At.X, fact.At.Y, (ulong)fact.Tick.Value, from, fact.OnBlow, fact.Swing);
        return EmitAsync(GameplayEventKind.VisualCue, payload, cancellationToken);
    }

    /// <summary>Whether this observer is shown a visual cue.</summary>
    /// <param name="fact">The fact.</param>
    public bool Shows(in VisualCueEvent fact) =>
        TryResolve(fact.Entity, out _)
        || (fact.Map == _observer.Position.Map && _observer.BaseChunks.Contains(ChunkCoord.FromTile(fact.At.ToTile())));

    /// <summary>Emits one spell fact.</summary>
    /// <param name="fact">The spell fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns>Whether the fact was queued.</returns>
    public ValueTask<bool> EmitAsync(in SpellEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Caster, out WireEntityId caster))
        {
            return Skipped();
        }

        var target = !fact.Target.IsNone && TryResolve(fact.Target, out WireEntityId resolved) ? resolved.Value : 0;
        var payload = new SpellNotice(caster.Value, target, fact.SpellId.Value, (byte)fact.Kind, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.SpellNotice, payload, cancellationToken);
    }

    /// <summary>Emits one death fact.</summary>
    /// <param name="fact">The death fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in EntityDiedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        uint? killer = null;
        if (fact.Killer is { } handle && TryResolve(handle, out WireEntityId killerAlias))
        {
            killer = killerAlias.Value;
        }

        var payload = new EntityDied(entity.Value, killer, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.EntityDied, payload, cancellationToken);
    }

    /// <summary>Emits one respawn fact.</summary>
    /// <param name="fact">The respawn fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in EntityRespawnedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new EntityRespawned(
            entity.Value,
            fact.Position.X,
            fact.Position.Y,
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.EntityRespawned, payload, cancellationToken);
    }

    /// <summary>Emits one experience award.</summary>
    /// <param name="fact">The experience fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ExperienceAwardedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new ExperienceAwarded(entity.Value, fact.Amount, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.ExperienceAwarded, payload, cancellationToken);
    }

    /// <summary>Emits one level-up fact.</summary>
    /// <param name="fact">The level fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in LevelUpEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new LevelUp(entity.Value, fact.NewLevel, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.LevelUp, payload, cancellationToken);
    }

    /// <summary>Emits one command rejection.</summary>
    /// <param name="fact">The rejection fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in CommandRejectedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Actor, out WireEntityId actor))
        {
            return Skipped();
        }

        var payload = new CommandRejected(
            actor.Value,
            fact.Sequence,
            (CommandRejectionReason)(int)fact.Reason,
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.CommandRejected, payload, cancellationToken);
    }

    /// <summary>Emits one item-use fact.</summary>
    /// <param name="fact">The item-use fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ItemUsedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new ItemUsed(entity.Value, fact.Slot, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.ItemUsed, payload, cancellationToken);
    }

    /// <summary>Emits one equip fact.</summary>
    /// <param name="fact">The equip fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ItemEquippedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new ItemEquipped(
            entity.Value,
            (EquipmentSlot)(int)fact.Slot,
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.ItemEquipped, payload, cancellationToken);
    }

    /// <summary>Emits one unequip fact.</summary>
    /// <param name="fact">The unequip fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ItemUnequippedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new ItemUnequipped(
            entity.Value,
            (EquipmentSlot)(int)fact.Slot,
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.ItemUnequipped, payload, cancellationToken);
    }

    /// <summary>Emits one drop fact.</summary>
    /// <param name="fact">The drop fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ItemDroppedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity)
            || !TryResolve(fact.GroundItem, out WireEntityId groundItem))
        {
            return Skipped();
        }

        var payload = new ItemDropped(entity.Value, groundItem.Value, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.ItemDropped, payload, cancellationToken);
    }

    /// <summary>Emits one pickup fact.</summary>
    /// <param name="fact">The pickup fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ItemPickedUpEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        // A stack that was taken whole is already gone, with its alias, and goes out as 0.
        _ = TryResolve(fact.GroundItem, out WireEntityId groundItem);
        var payload = new ItemPickedUp(entity.Value, groundItem.Value, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.ItemPickedUp, payload, cancellationToken);
    }

    /// <summary>Emits one opened shop.</summary>
    /// <param name="fact">The fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ShopOpenedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new ShopOpened(entity.Value, fact.Shop.Value, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.ShopOpened, payload, cancellationToken);
    }

    /// <summary>Emits one closed shop.</summary>
    /// <param name="fact">The fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ShopClosedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new ShopClosed(entity.Value, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.ShopClosed, payload, cancellationToken);
    }

    /// <summary>Emits one dialogue node shown to a player.</summary>
    /// <param name="fact">The fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in DialogueShownEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new DialogueShown(
            entity.Value,
            fact.Speaker.Value,
            fact.Dialogue.Value,
            fact.Node,
            fact.Choices,
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.DialogueShown, payload, cancellationToken);
    }

    /// <summary>Emits one dialogue closed fact.</summary>
    /// <param name="fact">The fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in DialogueClosedEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new DialogueClosed(entity.Value, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.DialogueClosed, payload, cancellationToken);
    }

    /// <summary>Emits one shop purchase.</summary>
    /// <param name="fact">The purchase fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ShopPurchaseEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new ShopPurchase(
            entity.Value,
            fact.Item.Value,
            fact.Amount,
            fact.TotalPrice,
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.ShopPurchase, payload, cancellationToken);
    }

    /// <summary>Emits one shop sale.</summary>
    /// <param name="fact">The sale fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in ShopSaleEvent fact, CancellationToken cancellationToken = default)
    {
        if (!TryResolve(fact.Entity, out WireEntityId entity))
        {
            return Skipped();
        }

        var payload = new ShopSale(
            entity.Value,
            fact.Item.Value,
            fact.Amount,
            fact.TotalPrice,
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.ShopSale, payload, cancellationToken);
    }

    /// <summary>Emits one party membership change.</summary>
    /// <param name="fact">The party fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in PartyChangedEvent fact, CancellationToken cancellationToken = default)
    {
        // Party membership is world-scoped and keyed by the durable identity, so the fact needs no alias
        // to resolve and can reach a member outside this observer's area of interest.
        var payload = new PartyChanged(
            fact.Entity.Value,
            (PartyChangeKind)(int)fact.Kind,
            fact.Leader.Value,
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.PartyChanged, payload, cancellationToken);
    }

    /// <summary>Emits one party roster with member names and vitals.</summary>
    /// <param name="fact">The roster fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in PartyRosterEvent fact, CancellationToken cancellationToken = default)
    {
        var count = Math.Clamp(fact.MemberCount, 0, PartyRosterEvent.MaxMembers);
        var members = fact.Members;

        // A roster is addressed to the players on it. An emitter whose character is not a member must not
        // encode the roster into another player's stream, even when the fact reaches it by mistake.
        if (_characterKey.IsEmpty || !RosterContains(members, count, _characterKey))
        {
            return Skipped();
        }

        var builder = ImmutableArray.CreateBuilder<PartyMember>(count);

        for (var index = 0; index < count; index++)
        {
            var member = members[index];
            builder.Add(new PartyMember(
                member.Member.Value,
                member.Name.ToString(),
                member.Hp,
                member.MaxHp));
        }

        var payload = new PartyRoster(
            fact.Party,
            fact.Leader.Value,
            count == 0 ? [] : builder.MoveToImmutable(),
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.PartyRoster, payload, cancellationToken);
    }

    /// <summary>Emits one visible trade state transition for this observer's perspective.</summary>
    /// <param name="fact">The trade state fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in TradeUpdatedEvent fact, CancellationToken cancellationToken = default)
    {
        bool localIsA = !_characterKey.IsEmpty && fact.ParticipantA.Equals(_characterKey);

        if (!localIsA && (_characterKey.IsEmpty || !fact.ParticipantB.Equals(_characterKey)))
        {
            // The fact is addressed to the two participants; an observer that is neither must never see it.
            return Skipped();
        }

        EntityKey partner = localIsA ? fact.ParticipantB : fact.ParticipantA;
        var offersA = ToOffers(fact.OffersA, fact.OfferCountA);
        var offersB = ToOffers(fact.OffersB, fact.OfferCountB);
        var payload = new TradeUpdated(
            fact.Trade,
            partner.Value,
            fact.Change,
            fact.Version,
            localIsA ? fact.ConfirmedA : fact.ConfirmedB,
            localIsA ? fact.ConfirmedB : fact.ConfirmedA,
            localIsA ? offersA : offersB,
            localIsA ? offersB : offersA,
            (ulong)fact.Tick.Value);

        return EmitAsync(GameplayEventKind.TradeUpdated, payload, cancellationToken);
    }

    /// <summary>Determines whether one durable identity appears in an inline roster prefix.</summary>
    /// <param name="members">The inline roster storage.</param>
    /// <param name="count">The number of valid entries.</param>
    /// <param name="key">The durable identity to find.</param>
    /// <returns><see langword="true"/> when the identity is on the roster.</returns>
    private static bool RosterContains(PartyMemberList members, int count, EntityKey key)
    {
        for (var index = 0; index < count; index++)
        {
            if (members[index].Member.Equals(key))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Copies one inline offer list into a wire payload list.</summary>
    /// <param name="offers">The inline offers.</param>
    /// <param name="count">The number of valid offers.</param>
    /// <returns>The wire-ready offers.</returns>
    private static ImmutableArray<CryBits.Contracts.TradeOfferSnapshot> ToOffers(TradeOfferList offers, int count)
    {
        var length = Math.Clamp(count, 0, TradeUpdatedEvent.MaxOffersPerSide);

        if (length == 0)
        {
            return [];
        }

        var builder = ImmutableArray.CreateBuilder<CryBits.Contracts.TradeOfferSnapshot>(length);
        for (var index = 0; index < length; index++)
        {
            builder.Add(offers[index]);
        }

        return builder.MoveToImmutable();
    }

    /// <summary>Emits one trade commitment.</summary>
    /// <param name="fact">The trade fact.</param>
    /// <param name="cancellationToken">Cancels a send waiting for queue space.</param>
    /// <returns><see langword="true"/> when the event was framed.</returns>
    public ValueTask<bool> EmitAsync(in TradeCommittedEvent fact, CancellationToken cancellationToken = default)
    {
        // The fact is addressed to the two participants; an observer that is neither must never see it,
        // even when it can resolve both aliases of the committed trade.
        bool localIsA = !_characterKey.IsEmpty && fact.ParticipantA.Equals(_characterKey);

        if (!localIsA && (_characterKey.IsEmpty || !fact.ParticipantB.Equals(_characterKey)))
        {
            return Skipped();
        }

        if (!TryResolve(fact.A, out WireEntityId first) || !TryResolve(fact.B, out WireEntityId second))
        {
            return Skipped();
        }

        var payload = new TradeCommitted(first.Value, second.Value, (ulong)fact.Tick.Value);
        return EmitAsync(GameplayEventKind.TradeCommitted, payload, cancellationToken);
    }

    private async ValueTask<bool> EmitAsync(
        GameplayEventKind kind,
        object payload,
        CancellationToken cancellationToken)
    {
        ushort messageId = GameplayEventIds.MessageId(kind);
        if (!_sender.TryEncode(kind, payload, out ReadOnlyMemory<byte> bytes, out _))
        {
            SkippedEventCount++;
            return false;
        }

        await _frames.SendAsync(
                messageId,
                GameplayChannels.ForEvent(messageId),
                bytes,
                cancellationToken)
            .ConfigureAwait(false);

        EmittedEventCount++;
        return true;
    }

    private bool TryResolve(EntityHandle handle, out WireEntityId alias)
    {
        if (_observer.Aliases.TryGetAlias(handle, out alias))
        {
            return true;
        }

        alias = WireEntityId.None;
        return false;
    }

    private ValueTask<bool> Skipped()
    {
        SkippedEventCount++;
        return ValueTask.FromResult(false);
    }
}
