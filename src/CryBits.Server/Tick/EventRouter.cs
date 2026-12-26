using CryBits.Contracts.Chat;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Common;
using CryBits.Contracts.Death;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Events;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Shops;
using CryBits.Contracts.Spawning;
using CryBits.Contracts.Trade;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Server.Ingress;
using CryBits.Server.Observability;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Server.World;
using CryBits.Simulation.Buffers;
using VisualEffectMoment = CryBits.Content.Definitions.VisualEffectMoment;

namespace CryBits.Server.Ticking;

/// <summary>
/// Sends the facts of a tick, and refusals, to the players who may hear of them.
/// </summary>
public sealed class EventRouter : IEventFanOutStep, ICommandRejectionSink, IProtocolErrorSink
{
    /// <summary>The most visual effects one observer is told about in one tick.</summary>
    public const int MaxVisualCuesPerTick = 32;

    private readonly ISessionManager _sessions;
    private readonly IContentReadiness _content;
    private readonly TickSessions _tickSessions;
    private readonly ObserverDirectory _observers;
    private readonly OutboundSends _sends;
    private readonly ServerMetrics _metrics;
    private readonly ModuleEventDispatcher? _moduleEvents;

    internal EventRouter(
        ISessionManager sessions,
        IContentReadiness content,
        TickSessions tickSessions,
        ObserverDirectory observers,
        OutboundSends sends,
        ServerMetrics metrics,
        ModuleEventDispatcher? moduleEvents)
    {
        _sessions = sessions;
        _content = content;
        _tickSessions = tickSessions;
        _observers = observers;
        _sends = sends;
        _metrics = metrics;
        _moduleEvents = moduleEvents;
    }

    private readonly List<Arrival> _arrivals = [];

    // Long enough for the newcomer's and the others' snapshots to be out before the effect.
    private const int ArrivalDelayTicks = 6;

    private readonly record struct Arrival(ZoneId Zone, EntityHandle Who, Position At, long DueTick);

    // A door to another zone raises no event of the simulation, so who came through it is remembered here.
    internal void Arriving(ZoneId zone, EntityHandle who, Position at, Tick tick) =>
        _arrivals.Add(new Arrival(zone, who, at, tick.Value + ArrivalDelayTicks));

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// The zone's whole-tick batch is drained once, after the zone committed its tick and after its
    /// replication pass refreshed the observer alias tables. Observers are visited in ascending session
    /// order, so two hosts that simulate the same tick frame the same bytes in the same order.
    /// </para>
    /// <para>
    /// Every fact is offered to every observer of the zone exactly once. A fact whose subject has no alias in
    /// one observer's table is skipped by the emitter, never encoded with a foreign alias (ADR-057): the
    /// observer either sees the entity's snapshot and its alias, or it does not receive the fact. A private
    /// chat line is not offered at all to an observer that is neither its addressee nor its sender.
    /// </para>
    /// <para>
    /// One observer's failure does not abort the tick and does not starve the others: the emission of that
    /// observer stops, the rest still run, and the fault is reported through
    /// <see cref="EventFanOutResult.Faulted"/> and the metrics.
    /// </para>
    /// <para>
    /// <b>Fault symmetry.</b> A send can fail in three shapes and they are classified the same way: the
    /// emitter throws synchronously, the emitter returns a faulted <see cref="ValueTask"/>, or the failure
    /// surfaces only when the pending send completes. All three count one fan-out fault and log at error
    /// level; cancellation is not a fault, because it belongs to a closing session. The two synchronous
    /// shapes mark <em>this</em> tick faulted. A failure that completes later cannot, because the tick never
    /// waits for a client's queue, so it is latched and reported by the next fan-out of any zone.
    /// </para>
    /// </remarks>
    public EventFanOutResult FanOut(ZoneTickPlan plan, Tick tick)
    {
        ShowArrivals(plan, tick);

        var batch = plan.EventBatch;
        if (batch is null)
        {
            return default;
        }

        // A fault that completed after the previous fan-out returned belongs to the next result, so it is
        // surfaced instead of being reduced to a metric nobody reads.
        var faulted = _sends.TakeFault();

        var consumed = batch.Count;
        var dropped = batch.DroppedCount;

        _metrics.EventsDropped(dropped);

        if (consumed == 0)
        {
            return new EventFanOutResult(0, dropped, faulted);
        }

        _metrics.EventsConsumed(consumed);

        var count = _tickSessions.InZone(plan.Zone.Id);

        for (var index = 0; index < count; index++)
        {
            var actor = _tickSessions.Found[index];

            if (actor.State != SessionState.Active
                || actor.HasDisconnected
                || !_observers.TryGetValue(actor.Id, out var entry)
                || entry.Zone != plan.Zone.Id)
            {
                // The session has no observer in this zone yet, or it belongs to another zone: it has no
                // alias table to resolve the facts against, so it must not receive them.
                continue;
            }

            try
            {
                EmitBatch(entry, batch, tick);
            }
            catch (OperationCanceledException)
            {
                // A cancelled send belongs to a closing session, not to the fan-out: the observer is skipped
                // and the remaining observers still receive theirs.
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _sends.ReportEmissionFault(exception, actor.Id, plan.Zone.Id, tick);
            }
        }

        // A synchronous failure of any observer — a throwing send or a faulted ValueTask — is picked up here,
        // so it marks the tick that produced the fact. A failure that surfaced while that tick was running is
        // reported by this drain; one that completes later is reported by the next one.
        faulted |= _sends.TakeFault();

        return new EventFanOutResult(consumed, dropped, faulted);
    }

    // A door to another zone raises no event of the simulation, so the host shows who came through it.
    private void ShowArrivals(ZoneTickPlan plan, Tick tick)
    {
        for (var index = _arrivals.Count - 1; index >= 0; index--)
        {
            var arrival = _arrivals[index];
            if (arrival.Zone != plan.Zone.Id || tick.Value < arrival.DueTick)
            {
                continue;
            }

            _arrivals.RemoveAt(index);
            if (!plan.Zone.World.Entities.IsAlive(arrival.Who))
            {
                continue;
            }

            var count = _tickSessions.InZone(plan.Zone.Id);
            if (_content.Snapshot is not { } content)
            {
                continue;
            }

            foreach (var effect in content.Definitions.VisualEffects.Items)
            {
                if (effect.Moment != VisualEffectMoment.Appear)
                {
                    continue;
                }

                var fact = new VisualCueEvent(
                    arrival.Who, effect.Id, arrival.At.Map, arrival.At.World, tick, arrival.Who);
                for (var session = 0; session < count; session++)
                {
                    if (_observers.TryGetValue(_tickSessions.Found[session].Id, out var entry)
                        && entry.Zone == plan.Zone.Id)
                    {
                        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));
                    }
                }
            }
        }
    }

    /// <summary>Offers every type's facts of one tick to one observer, in batch order.</summary>
    /// <param name="entry">The observer whose alias table resolves the payloads.</param>
    /// <param name="batch">The zone's whole-tick batch.</param>
    /// <param name="tick">The authoritative tick the facts belong to.</param>
    /// <remarks>
    /// Emission order inside a type is the emission order of the phase that produced it, and the type order
    /// is fixed by this method, so the frames a session receives are a function of the tick only. Every
    /// emitter call is observed instead of awaited: the tick never blocks on a client's queue.
    /// </remarks>
    private void EmitBatch(ServerObserverReplication entry, TickEventAccumulator batch, Tick tick)
    {
        // A rejection is not a broadcast: only the player whose command was refused hears of it.
        var rejections = batch.Read<CommandRejectedEvent>();
        for (var index = 0; index < rejections.Length; index++)
        {
            if (rejections[index].Actor == entry.LocalPlayer)
            {
                _sends.SendEvent(entry, entry.Emitter.EmitAsync(rejections[index]));
            }
        }

        var chat = batch.Read<ChatMessageEvent>();
        for (var index = 0; index < chat.Length; index++)
        {
            EmitFact(entry, chat[index]);
        }

        var damage = batch.Read<DamageDealtEvent>();
        for (var index = 0; index < damage.Length; index++)
        {
            EmitFact(entry, damage[index]);
        }

        // Bounded per observer, so a crowd of effects cannot fill the reliable channel.
        var visuals = batch.Read<VisualCueEvent>();
        var sent = 0;
        for (var index = 0; index < visuals.Length && sent < MaxVisualCuesPerTick; index++)
        {
            if (entry.Emitter.Shows(visuals[index]))
            {
                _sends.SendEvent(entry, entry.Emitter.EmitAsync(visuals[index]));
                sent++;
            }
        }

        var died = batch.Read<EntityDiedEvent>();
        for (var index = 0; index < died.Length; index++)
        {
            EmitFact(entry, died[index]);
        }

        var respawned = batch.Read<EntityRespawnedEvent>();
        for (var index = 0; index < respawned.Length; index++)
        {
            EmitFact(entry, respawned[index]);
        }

        var experience = batch.Read<ExperienceAwardedEvent>();
        for (var index = 0; index < experience.Length; index++)
        {
            EmitFact(entry, experience[index]);
        }

        var levelUp = batch.Read<LevelUpEvent>();
        for (var index = 0; index < levelUp.Length; index++)
        {
            EmitFact(entry, levelUp[index]);
        }

        var itemUsed = batch.Read<ItemUsedEvent>();
        for (var index = 0; index < itemUsed.Length; index++)
        {
            EmitFact(entry, itemUsed[index]);
        }

        var equipped = batch.Read<ItemEquippedEvent>();
        for (var index = 0; index < equipped.Length; index++)
        {
            EmitFact(entry, equipped[index]);
        }

        var unequipped = batch.Read<ItemUnequippedEvent>();
        for (var index = 0; index < unequipped.Length; index++)
        {
            EmitFact(entry, unequipped[index]);
        }

        var dropped = batch.Read<ItemDroppedEvent>();
        for (var index = 0; index < dropped.Length; index++)
        {
            EmitFact(entry, dropped[index]);
        }

        var pickedUp = batch.Read<ItemPickedUpEvent>();
        for (var index = 0; index < pickedUp.Length; index++)
        {
            EmitFact(entry, pickedUp[index]);
        }

        // The shop window concerns only the player who asked.
        var opened = batch.Read<ShopOpenedEvent>();
        for (var index = 0; index < opened.Length; index++)
        {
            if (opened[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, opened[index]);
            }
        }

        var closed = batch.Read<ShopClosedEvent>();
        for (var index = 0; index < closed.Length; index++)
        {
            if (closed[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, closed[index]);
            }
        }

        // A conversation concerns only the player it is held with.
        var cues = batch.Read<EventCueEvent>();
        for (var index = 0; index < cues.Length; index++)
        {
            if (cues[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, cues[index]);
            }
        }

        var dialogueShown = batch.Read<DialogueShownEvent>();
        for (var index = 0; index < dialogueShown.Length; index++)
        {
            if (dialogueShown[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, dialogueShown[index]);
            }
        }

        var dialogueClosed = batch.Read<DialogueClosedEvent>();
        for (var index = 0; index < dialogueClosed.Length; index++)
        {
            if (dialogueClosed[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, dialogueClosed[index]);
            }
        }

        var purchased = batch.Read<ShopPurchaseEvent>();
        for (var index = 0; index < purchased.Length; index++)
        {
            EmitFact(entry, purchased[index]);
        }

        var sold = batch.Read<ShopSaleEvent>();
        for (var index = 0; index < sold.Length; index++)
        {
            EmitFact(entry, sold[index]);
        }

        // A visible trade update must precede the commit fact: the client applies the updates and then
        // clears the window on the commit. Emitting the commit first would let a late Confirmed update
        // re-open the closed window and leave the waiting flag stuck.
        var tradeUpdates = batch.Read<TradeUpdatedEvent>();
        for (var index = 0; index < tradeUpdates.Length; index++)
        {
            var update = tradeUpdates[index];

            if (update.ParticipantA.Equals(entry.CharacterKey)
                || update.ParticipantB.Equals(entry.CharacterKey))
            {
                EmitFact(entry, update);
            }
        }

        var trade = batch.Read<TradeCommittedEvent>();
        for (var index = 0; index < trade.Length; index++)
        {
            var committed = trade[index];

            if (committed.ParticipantA.Equals(entry.CharacterKey)
                || committed.ParticipantB.Equals(entry.CharacterKey))
            {
                EmitFact(entry, committed);
            }
        }

        if (_moduleEvents is not null && entry.Observer is { } observer)
        {
            _moduleEvents.Dispatch(
                observer,
                entry.LocalPlayer,
                batch,
                (ulong)tick.Value,
                message => _sends.SendEvent(entry, entry.Emitter.EmitModuleAsync(message)));
        }
    }

    /// <summary>Frames one chat fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ChatMessageEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one damage fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in DamageDealtEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one death fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in EntityDiedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one respawn fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in EntityRespawnedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one experience fact for one observer.</summary>

    private void EmitFact(ServerObserverReplication entry, in ExperienceAwardedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one level-up fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in LevelUpEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one item-use fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemUsedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one equip fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemEquippedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one unequip fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemUnequippedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one drop fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemDroppedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one pickup fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemPickedUpEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one shop-opened fact for its player.</summary>
    private void EmitFact(ServerObserverReplication entry, in ShopOpenedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one shop-closed fact for its player.</summary>
    private void EmitFact(ServerObserverReplication entry, in ShopClosedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    private void EmitFact(ServerObserverReplication entry, in EventCueEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one dialogue-shown fact for its player.</summary>
    private void EmitFact(ServerObserverReplication entry, in DialogueShownEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one dialogue-closed fact for its player.</summary>
    private void EmitFact(ServerObserverReplication entry, in DialogueClosedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one shop-purchase fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ShopPurchaseEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one shop-sale fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ShopSaleEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one trade-commit fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in TradeCommittedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one visible trade-state fact for one participant.</summary>
    private void EmitFact(ServerObserverReplication entry, in TradeUpdatedEvent fact) =>
        _sends.SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <inheritdoc />
    public void Reject(SessionId session, ProtocolErrorCode code, string detail)
    {
        if (!_sessions.TryGetFrames(session, out var frames))
        {
            // The session already closed; there is no peer left to tell.
            return;
        }

        _metrics.ProtocolError((ushort)code);

        var send = frames.SendProtocolErrorAsync(code, detail);
        if (!send.IsCompletedSuccessfully)
        {
            _ = _sends.ObserveAsync(send.AsTask(), session);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// This is the ingress rejection path: a frame is refused before the graph runs, so the fact is not part of
    /// the zone's event batch and is never fanned out. It is delivered to the acting session's observer only,
    /// because a rejection names the actor that must learn about it.
    /// </para>
    /// </remarks>
    public void Reject(in CryBits.Contracts.Common.CommandRejectedEvent rejection)
    {
        if (!_observers.TryFindSession(rejection.Actor, out var session)
            || !_observers.TryGetValue(session, out var entry))
        {
            // A rejection for a session that is not replicated (or names no actor) has nowhere to go; the
            // ingress metrics and the log already recorded it.
            return;
        }

        var send = entry.Emitter.EmitAsync(rejection);
        if (!send.IsCompletedSuccessfully)
        {
            _ = _sends.ObserveAsync(send.AsTask(), entry.Session);
        }
    }
}
