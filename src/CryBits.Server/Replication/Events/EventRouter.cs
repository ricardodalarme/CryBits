using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Server.Operations;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Sessions.Drain;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Game;

namespace CryBits.Server.Replication.Events;

/// <summary>
/// Sends the facts of a tick, and refusals, to the players who may hear of them.
/// </summary>
public sealed class EventRouter : IEventFanOutStep, ICommandRejectionSink, IProtocolErrorSink
{
    private readonly ISessionManager _sessions;
    private readonly IContentReadiness _content;
    private readonly TickSessions _tickSessions;
    private readonly ObserverDirectory _observers;
    private readonly OutboundSends _sends;
    private readonly ServerMetrics _metrics;
    private readonly ModuleEventDispatcher _events;

    internal EventRouter(
        ISessionManager sessions,
        IContentReadiness content,
        TickSessions tickSessions,
        ObserverDirectory observers,
        OutboundSends sends,
        ServerMetrics metrics,
        ModuleEventDispatcher events
    )
    {
        _sessions = sessions;
        _content = content;
        _tickSessions = tickSessions;
        _observers = observers;
        _sends = sends;
        _metrics = metrics;
        _events = events;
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

            if (
                actor.State != SessionState.Active
                || actor.HasDisconnected
                || !_observers.TryGetValue(actor.Id, out var entry)
                || entry.Zone != plan.Zone.Id
            )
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

        TellOtherZones(plan.Zone.Id, batch, tick);

        // A synchronous failure of any observer — a throwing send or a faulted ValueTask — is picked up here,
        // so it marks the tick that produced the fact. A failure that surfaced while that tick was running is
        // reported by this drain; one that completes later is reported by the next one.
        faulted |= _sends.TakeFault();

        return new EventFanOutResult(consumed, dropped, faulted);
    }

    // Chat that is not about a place reaches players of other zones too. A handle means nothing there.
    private void TellOtherZones(ZoneId zone, TickEventAccumulator batch, Tick tick)
    {
        var lines = batch.Read<ChatMessageEvent>();
        if (lines.IsEmpty)
        {
            return;
        }

        foreach (var entry in _observers.Values)
        {
            if (entry.Zone == zone)
            {
                continue;
            }

            foreach (ref readonly var line in lines)
            {
                if (line.CrossesZones)
                {
                    var away = line with { Sender = EntityHandle.None };
                    Offer(entry, in away, tick);
                }
            }
        }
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
                    arrival.Who,
                    effect.Id,
                    arrival.At.Map,
                    arrival.At.World,
                    tick,
                    arrival.Who
                );
                for (var session = 0; session < count; session++)
                {
                    if (
                        _observers.TryGetValue(_tickSessions.Found[session].Id, out var entry)
                        && entry.Zone == plan.Zone.Id
                    )
                    {
                        Offer(entry, in fact, tick);
                    }
                }
            }
        }
    }

    /// <summary>Offers the facts of one tick to one observer.</summary>
    private void EmitBatch(ServerObserverReplication entry, TickEventAccumulator batch, Tick tick)
    {
        if (entry.Observer is { } observer)
        {
            var skipped = _events.Dispatch(
                observer,
                entry.LocalPlayer,
                batch,
                (ulong)tick.Value,
                message => _sends.SendEvent(entry, entry.Emitter.EmitModuleAsync(message)),
                entry.CharacterKey
            );
            _metrics.EventsSkipped(skipped);
        }
    }

    /// <summary>Offers one fact the host raised itself to one observer.</summary>
    internal void Offer<TFact>(ServerObserverReplication entry, in TFact fact, Tick tick)
        where TFact : struct
    {
        if (entry.Observer is { } observer)
        {
            _events.Offer(in fact, observer, entry.LocalPlayer, entry.CharacterKey, (ulong)tick.Value, message =>
                _sends.SendEvent(entry, entry.Emitter.EmitModuleAsync(message))
            );
        }
    }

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
    public void Reject(in Contracts.Common.CommandRejectedEvent rejection)
    {
        if (
            !_observers.TryFindSession(rejection.Actor, out var session)
            || !_observers.TryGetValue(session, out var entry)
        )
        {
            // A rejection for a session that is not replicated (or names no actor) has nowhere to go; the
            // ingress metrics and the log already recorded it.
            return;
        }

        Offer(entry, in rejection, rejection.Tick);
    }
}
