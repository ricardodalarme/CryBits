using System.Collections.Immutable;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Trade;

/// <summary>
/// The global-domain system that applies trade commands, commits both-confirmed sessions, and cancels the
/// sessions that a lifecycle change invalidated.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.GlobalDomain"/> after the ground-item and NPC-spawn systems.
/// Ground items write <see cref="InventoryState"/> and spawn writes <see cref="Position"/> and
/// <see cref="VitalPools"/>, so the declared ordering is what keeps a pickup, drop, or spawn of the same tick
/// from racing a trade commit or a participant eligibility check. Every other inventory writer (inventory,
/// equipment, hotbar, shops) runs in the <see cref="SystemPhase.Simulation"/> phase, so no further ordering
/// is needed and the graph has no write/write ambiguity.
/// </para>
/// <para>
/// One registry belongs to one zone (ADR-053). The system rejects a context whose zone differs from the
/// registry's zone, so a composition mistake cannot make one zone address another zone's sessions or
/// handles.
/// </para>
/// <para>
/// An offer reserves its slot in <see cref="TradeRegistry"/> at offer time. The composition root must pass
/// that same registry as the <see cref="IInventoryReservationQuery"/>
/// of the inventory, equipment, hotbar, shop, and ground-item systems; a mixed set would let one of them
/// spend a slot the trade already reserved.
/// </para>
/// <para>
/// The commit happens in the tick that records the second confirmation, in the command's own order. Both
/// inventories are written from one validated plan, then the <see cref="TradeCommittedEvent"/> is emitted,
/// so no consumer observes a committed trade with a half-applied inventory. A rejected commit is reported
/// against the confirming command with a stable <see cref="CommandRejectionReason"/>.
/// </para>
/// <para>
/// The inventory write is visible to replication on the commit tick, while the
/// <see cref="TradeCommittedEvent"/> fact is held until the durability port reports the pair stored
/// (<see cref="ITradeJournal.IsStored"/>). This is deliberate and accepted: a client may briefly see the
/// swapped stacks before the pair transaction is durable, and a stop before it is stored reloads the
/// pre-trade rows on the next login with the total item count conserved.
/// </para>
/// <para>
/// A session is ephemeral. The system cancels a session whose participant died, vanished from the world,
/// or started a zone handoff; the coordinator calls
/// <see cref="TradeRegistry.CancelFor"/> on disconnect and on restart. Cancelling releases every
/// reservation and leaves both inventories untouched.
/// </para>
/// </remarks>
[System(
    Name = "rpg.trade",
    Phase = SystemPhase.GlobalDomain,
    Reads = [
        typeof(AttackState),
        typeof(EquipmentState),
        typeof(InventoryState),
        typeof(PlayerProfile),
        typeof(Position),
        typeof(VitalPools),
        typeof(ZoneTransfer),
    ],
    Writes = [typeof(InventoryState)],
    RunsAfter = ["rpg.ground_items", "rpg.npc_spawn"],
    Cadence = 1
)]
public sealed class TradeSystem : ISystem
{
    private readonly IItemHistoryJournal? _history;
    private readonly ItemChanges _items;
    private readonly List<PendingTradeEvent> _pendingEvents = [];
    private readonly TradeChangeFact[] _changes = new TradeChangeFact[TradeRegistry.ChangeCapacity];

    /// <summary>Initializes the trade system.</summary>
    /// <param name="registry">
    /// The world coordinator's trade registry. The composition root must also use it as the inventory
    /// reservation query of every inventory-mutating system.
    /// </param>
    /// <param name="history">The item history port, or <see langword="null"/> when history is off.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is <see langword="null"/>.</exception>
    public TradeSystem(TradeRegistry registry, IItemHistoryJournal? history = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        Registry = registry;
        _history = history;

        // The trade journal stores the history facts with the trade, so the owner writes the bags without
        // recording the difference again.
        _items = new ItemChanges(registry);
    }

    /// <summary>Gets the registry this system drives.</summary>
    public TradeRegistry Registry { get; }

    /// <summary>Gets the number of commit facts waiting for the durability port to report stored.</summary>
    public int PendingEventCount => _pendingEvents.Count;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (!Registry.Zone.Equals(context.Random.Zone))
        {
            throw new InvalidOperationException(
                $"The trade registry serves zone {Registry.Zone} but the tick runs zone {context.Random.Zone}; one registry belongs to exactly one zone (ADR-053)."
            );
        }

        var tick = context.Tick.Tick;
        Registry.Advance(tick);
        CancelInvalidSessions(context, tick);
        EmitPendingChanges(context);
        EmitStoredEvents(context);

        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var invites = commands.Get<PlayerCommand<InviteToTrade>>();
        for (var index = 0; index < invites.Length; index++)
        {
            Invite(context, invites[index], tick);
        }

        EmitPendingChanges(context);

        var accepts = commands.Get<PlayerCommand<AcceptTrade>>();
        for (var index = 0; index < accepts.Length; index++)
        {
            Accept(context, accepts[index], tick);
        }

        EmitPendingChanges(context);

        var offers = commands.Get<PlayerCommand<OfferTrade>>();
        for (var index = 0; index < offers.Length; index++)
        {
            Offer(context, offers[index], tick);
        }

        EmitPendingChanges(context);

        var cancels = commands.Get<PlayerCommand<CancelTrade>>();
        for (var index = 0; index < cancels.Length; index++)
        {
            Cancel(context, cancels[index], tick);
        }

        EmitPendingChanges(context);

        // Confirmations are applied last so a same-tick offer is part of the version the both-confirmed
        // commit validates. Cross-type order is fixed here, not inherited from declaration order in the
        // buffer.
        var confirms = commands.Get<PlayerCommand<ConfirmTrade>>();
        for (var index = 0; index < confirms.Length; index++)
        {
            Confirm(context, confirms[index], tick);
        }

        EmitPendingChanges(context);
    }

    /// <summary>Applies one invite request.</summary>
    private void Invite(in SystemContext context, in PlayerCommand<InviteToTrade> command, Tick tick)
    {
        if (
            !TryResolvePlayer(context, command.Actor, out var actorKey, out var reason)
            || !TryResolvePlayer(context, command.Command.Target, out var targetKey, out reason)
        )
        {
            Reject(context, command.Actor, command.Sequence, reason, tick);
            return;
        }

        if (StaffBlocked(context.World, command.Actor) || StaffBlocked(context.World, command.Command.Target))
        {
            RejectStaff(context, command.Actor, command.Sequence, tick);
            return;
        }

        if (
            !context.Content.Rules.FairPlay.TradeInCombat
            && (
                FightRules.InCombat(context.World, context.Tick, command.Actor)
                || FightRules.InCombat(context.World, context.Tick, command.Command.Target)
            )
        )
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InCombat, tick);
            return;
        }

        if (!InReach(context, command.Actor, command.Command.Target))
        {
            RejectTooFar(context, command.Actor, command.Sequence, tick);
            return;
        }

        if (!Registry.TryInvite(tick, actorKey, command.Actor, targetKey, command.Command.Target, out var failure))
        {
            Reject(context, command.Actor, command.Sequence, Map(failure), tick);
        }
    }

    /// <summary>Applies one accepted invite.</summary>
    private void Accept(in SystemContext context, in PlayerCommand<AcceptTrade> command, Tick tick)
    {
        if (
            !TryResolvePlayer(context, command.Actor, out var actorKey, out var reason)
            || !TryResolvePlayer(context, command.Command.Target, out var targetKey, out reason)
        )
        {
            Reject(context, command.Actor, command.Sequence, reason, tick);
            return;
        }

        if (StaffBlocked(context.World, command.Actor) || StaffBlocked(context.World, command.Command.Target))
        {
            RejectStaff(context, command.Actor, command.Sequence, tick);
            return;
        }

        if (
            !context.Content.Rules.FairPlay.TradeInCombat
            && (
                FightRules.InCombat(context.World, context.Tick, command.Actor)
                || FightRules.InCombat(context.World, context.Tick, command.Command.Target)
            )
        )
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InCombat, tick);
            return;
        }

        if (!InReach(context, command.Actor, command.Command.Target))
        {
            RejectTooFar(context, command.Actor, command.Sequence, tick);
            return;
        }

        if (!Registry.TryAccept(tick, actorKey, targetKey, out var failure))
        {
            Reject(context, command.Actor, command.Sequence, Map(failure), tick);
        }
    }

    // Whether two players stand close enough to start a trade, counted in tiles in any direction.
    private static bool InReach(in SystemContext context, EntityHandle actor, EntityHandle target)
    {
        var tiles = context.Content.Rules.FairPlay.TradeReachTiles;
        if (tiles == 0 || !context.World.Has<Position>(actor) || !context.World.Has<Position>(target))
        {
            return true;
        }

        var from = context.World.Read<Position>(actor);
        var to = context.World.Read<Position>(target);
        var reach = (long)tiles * WorldUnits.PerTile;
        return from.Map == to.Map
            && Math.Abs((long)from.World.X - to.World.X) <= reach
            && Math.Abs((long)from.World.Y - to.World.Y) <= reach;
    }

    private static void RejectTooFar(in SystemContext context, EntityHandle actor, uint sequence, Tick tick) =>
        context.Events?.Emit(
            new CommandRejectedEvent(
                actor,
                sequence,
                CommandRejectionReason.Custom,
                tick,
                RefusalText.From("ui.refusal.trade_too_far")
            )
        );

    /// <summary>Applies one offer request against the actor's current inventory.</summary>
    private void Offer(in SystemContext context, in PlayerCommand<OfferTrade> command, Tick tick)
    {
        if (
            !TryResolvePlayer(context, command.Actor, out var actorKey, out var reason)
            || !TryResolvePlayer(context, command.Command.Target, out var targetKey, out reason)
        )
        {
            Reject(context, command.Actor, command.Sequence, reason, tick);
            return;
        }

        if (!context.World.Has<InventoryState>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState, tick);
            return;
        }

        if (StaffBlocked(context.World, command.Actor) || StaffBlocked(context.World, command.Command.Target))
        {
            RejectStaff(context, command.Actor, command.Sequence, tick);
            return;
        }

        var inventory = context.World.Read<InventoryState>(command.Actor);

        if (
            !Registry.TryOffer(
                tick,
                actorKey,
                targetKey,
                inventory,
                command.Command.InventorySlot,
                command.Command.Amount,
                out var failure
            )
        )
        {
            Reject(context, command.Actor, command.Sequence, Map(failure), tick);
        }
    }

    /// <summary>Applies one confirmation and commits when both sides confirmed the same version.</summary>
    private void Confirm(in SystemContext context, in PlayerCommand<ConfirmTrade> command, Tick tick)
    {
        if (
            !TryResolvePlayer(context, command.Actor, out var actorKey, out var reason)
            || !TryResolvePlayer(context, command.Command.Target, out var targetKey, out reason)
        )
        {
            Reject(context, command.Actor, command.Sequence, reason, tick);
            return;
        }

        if (
            !context.Content.Rules.FairPlay.TradeInCombat
            && (
                FightRules.InCombat(context.World, context.Tick, command.Actor)
                || FightRules.InCombat(context.World, context.Tick, command.Command.Target)
            )
        )
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InCombat, tick);
            return;
        }

        if (!Registry.TryConfirm(tick, actorKey, targetKey, command.Command.Version, out var failure))
        {
            Reject(context, command.Actor, command.Sequence, Map(failure), tick);
            return;
        }

        EmitPendingChanges(context);

        if (!Registry.TryGetSession(actorKey, out var session) || session.State != TradeState.Confirmed)
        {
            return;
        }

        Commit(context, session, command.Actor, command.Sequence, tick);
        EmitPendingChanges(context);
    }

    /// <summary>Emits one visible trade-state fact per buffered registry transition.</summary>
    /// <param name="context">The tick context whose event buffer receives the facts.</param>
    private void EmitPendingChanges(in SystemContext context)
    {
        if (context.Events is null)
        {
            // No sink to receive the facts: leave them pending instead of draining them into nothing.
            return;
        }

        var count = Registry.DrainPendingChanges(_changes);
        if (count == 0)
        {
            return;
        }

        for (var index = 0; index < count; index++)
        {
            var change = _changes[index];
            var eventFact = new TradeUpdatedEvent(
                change.Trade.Value,
                change.ParticipantA,
                change.ParticipantB,
                change.Kind,
                change.Version,
                change.ConfirmedA,
                change.ConfirmedB,
                change.OffersA,
                change.OffersB,
                change.OfferCountA,
                change.OfferCountB,
                change.Tick
            );

            context.Events.Emit(eventFact);
        }
    }

    /// <summary>Applies one cancellation request.</summary>
    private void Cancel(in SystemContext context, in PlayerCommand<CancelTrade> command, Tick tick)
    {
        if (
            !TryResolvePlayer(context, command.Actor, out var actorKey, out var reason)
            || !TryResolvePlayer(context, command.Command.Target, out var targetKey, out reason)
        )
        {
            Reject(context, command.Actor, command.Sequence, reason, tick);
            return;
        }

        if (!Registry.TryCancel(tick, actorKey, targetKey, out var failure))
        {
            Reject(context, command.Actor, command.Sequence, Map(failure), tick);
        }
    }

    /// <summary>Commits one both-confirmed session and applies its plan.</summary>
    private void Commit(
        in SystemContext context,
        in TradeSessionView session,
        EntityHandle confirmingActor,
        uint sequence,
        Tick tick
    )
    {
        var world = context.World;

        if (
            !world.Entities.IsAlive(session.HandleA)
            || !world.Entities.IsAlive(session.HandleB)
            || !world.Has<InventoryState>(session.HandleA)
            || !world.Has<InventoryState>(session.HandleB)
        )
        {
            Registry.CancelFor(session.ParticipantA, TradeCancelReason.Disconnect, tick);
            Reject(context, confirmingActor, sequence, CommandRejectionReason.UnknownTarget, tick);
            return;
        }

        var inventoryA = world.Read<InventoryState>(session.HandleA);
        var inventoryB = world.Read<InventoryState>(session.HandleB);
        Span<TradeOffer> offersA = stackalloc TradeOffer[TradeRegistry.MaxOffersPerSide];
        Span<TradeOffer> offersB = stackalloc TradeOffer[TradeRegistry.MaxOffersPerSide];
        Registry.OffersOf(session.Id, session.ParticipantA).CopyTo(offersA);
        Registry.OffersOf(session.Id, session.ParticipantB).CopyTo(offersB);

        // Gathered before the commit so the journal can store the history with the trade. The facts of a
        // refused commit are dropped with this list.
        var history = TradeHistory(
            in context,
            session.ParticipantA,
            session.ParticipantB,
            offersA,
            offersB,
            inventoryA,
            inventoryB,
            session.Id
        );

        if (
            !Registry.TryCommit(
                context.Content,
                tick,
                session.Id,
                inventoryA,
                inventoryB,
                out var plan,
                out var failure,
                world.Has<EquipmentState>(session.HandleA) ? world.Read<EquipmentState>(session.HandleA) : null,
                world.Has<EquipmentState>(session.HandleB) ? world.Read<EquipmentState>(session.HandleB) : null,
                history
            )
        )
        {
            Reject(context, confirmingActor, sequence, Map(failure), tick);
            return;
        }

        var writeContext = new ItemChangeContext(in context);
        if (!plan.InventoryA.Equals(inventoryA))
        {
            _ = _items.Write(writeContext, session.HandleA, plan.InventoryA);
        }

        if (!plan.InventoryB.Equals(inventoryB))
        {
            _ = _items.Write(writeContext, session.HandleB, plan.InventoryB);
        }

        if (!Registry.JournalStoresHistory)
        {
            foreach (var fact in history)
            {
                _ = _history!.TryRecord(in fact);
            }
        }

        if (Registry.IsStored(plan.Trade))
        {
            context.Events?.Emit(plan.Event);
        }
        else
        {
            _pendingEvents.Add(new PendingTradeEvent(plan.Trade, plan.Event));
        }
    }

    /// <summary>
    /// Lists the traded stacks as moved for both sides, giving side first. Each row carries the balance
    /// around that one offer, so a row says who gave and who received even when both offer the same item.
    /// </summary>
    private ImmutableArray<ItemHistoryFact> TradeHistory(
        in SystemContext context,
        EntityKey participantA,
        EntityKey participantB,
        ReadOnlySpan<TradeOffer> offersA,
        ReadOnlySpan<TradeOffer> offersB,
        in InventoryState beforeA,
        in InventoryState beforeB,
        TradeId trade
    )
    {
        if (_history is null)
        {
            return [];
        }

        var facts = new FactList();
        for (var index = 0; index < offersA.Length; index++)
        {
            var offer = offersA[index];
            var shift = -Offered(offersA[..index], offer.Item);
            RecordTradeStack(
                in context,
                facts,
                participantA,
                participantB,
                offer,
                ItemHistoryFacts.Total(beforeA, offer.Item) + shift,
                ItemHistoryFacts.Total(beforeB, offer.Item) - shift,
                trade
            );
        }

        for (var index = 0; index < offersB.Length; index++)
        {
            var offer = offersB[index];
            var shift = Offered(offersA, offer.Item) - Offered(offersB[..index], offer.Item);
            RecordTradeStack(
                in context,
                facts,
                participantB,
                participantA,
                offer,
                ItemHistoryFacts.Total(beforeB, offer.Item) + shift,
                ItemHistoryFacts.Total(beforeA, offer.Item) - shift,
                trade
            );
        }

        return facts.Facts.ToImmutable();
    }

    private static int Offered(ReadOnlySpan<TradeOffer> offers, ContentId<ItemDefinition> item)
    {
        var total = 0;
        foreach (var offer in offers)
        {
            if (offer.Item.Equals(item))
            {
                total += offer.Amount;
            }
        }

        return total;
    }

    private static void RecordTradeStack(
        in SystemContext context,
        IItemHistoryJournal journal,
        EntityKey giver,
        EntityKey receiver,
        in TradeOffer offer,
        int giverBefore,
        int receiverBefore,
        TradeId trade
    )
    {
        ItemHistoryFacts.Record(
            in context,
            journal,
            giver,
            ItemChangeKind.Moved,
            ItemHistoryReasons.Trade,
            offer.Item,
            offer.Amount,
            giverBefore,
            giverBefore - offer.Amount,
            other: receiver,
            reference: trade.Value
        );
        ItemHistoryFacts.Record(
            in context,
            journal,
            receiver,
            ItemChangeKind.Moved,
            ItemHistoryReasons.Trade,
            offer.Item,
            offer.Amount,
            receiverBefore,
            receiverBefore + offer.Amount,
            other: giver,
            reference: trade.Value
        );
    }

    /// <summary>Emits every held commit fact whose pair the durability port reports stored.</summary>
    private void EmitStoredEvents(in SystemContext context)
    {
        if (_pendingEvents.Count == 0)
        {
            return;
        }

        var index = 0;
        while (index < _pendingEvents.Count)
        {
            var pending = _pendingEvents[index];
            if (!Registry.IsStored(pending.Trade))
            {
                index++;
                continue;
            }

            context.Events?.Emit(pending.Event);
            _pendingEvents.RemoveAt(index);
        }
    }

    /// <summary>Cancels the sessions a death, a despawn, or a zone handoff invalidated.</summary>
    private void CancelInvalidSessions(in SystemContext context, Tick tick)
    {
        Span<TradeSessionView> sessions = stackalloc TradeSessionView[TradeRegistry.SessionCapacity];
        var count = Registry.CollectSessions(sessions);

        for (var index = 0; index < count; index++)
        {
            var session = sessions[index];

            if (session.State is TradeState.Committed or TradeState.Cancelled)
            {
                continue;
            }

            if (TryGetInvalidReason(context.World, session.HandleA, out var reasonA))
            {
                Registry.CancelFor(session.ParticipantA, reasonA, tick);
                continue;
            }

            if (TryGetInvalidReason(context.World, session.HandleB, out var reasonB))
            {
                Registry.CancelFor(session.ParticipantB, reasonB, tick);
            }
        }
    }

    /// <summary>Determines whether a participant can no longer complete a trade, and why.</summary>
    private static bool TryGetInvalidReason(World world, EntityHandle handle, out TradeCancelReason reason)
    {
        if (!world.Entities.IsAlive(handle))
        {
            reason = TradeCancelReason.Disconnect;
            return true;
        }

        if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
        {
            reason = TradeCancelReason.ZoneTransfer;
            return true;
        }

        if (world.Has<VitalPools>(handle) && world.Read<VitalPools>(handle).IsDead)
        {
            reason = TradeCancelReason.Death;
            return true;
        }

        reason = TradeCancelReason.Command;
        return false;
    }

    /// <summary>Resolves a command handle into the durable identity of an eligible player.</summary>
    private static bool TryResolvePlayer(
        in SystemContext context,
        EntityHandle handle,
        out EntityKey key,
        out CommandRejectionReason reason
    )
    {
        key = EntityKey.Empty;
        reason = CommandRejectionReason.UnknownTarget;

        var world = context.World;
        if (!world.Entities.IsAlive(handle))
        {
            return false;
        }

        if (!world.Has<PlayerProfile>(handle) || !world.Has<Position>(handle) || !world.Has<InventoryState>(handle))
        {
            reason = CommandRejectionReason.InvalidState;
            return false;
        }

        if (world.Has<VitalPools>(handle) && world.Read<VitalPools>(handle).IsDead)
        {
            reason = CommandRejectionReason.InvalidState;
            return false;
        }

        if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
        {
            reason = CommandRejectionReason.InvalidState;
            return false;
        }

        key = world.Entities.Key(handle);
        reason = CommandRejectionReason.InvalidState;
        return !key.IsEmpty;
    }

    /// <summary>Maps a domain failure onto the stable rejection reason a client sees.</summary>
    private static CommandRejectionReason Map(TradeFailure failure) =>
        failure switch
        {
            TradeFailure.InvalidTarget => CommandRejectionReason.UnknownTarget,
            TradeFailure.SlotOutOfRange or TradeFailure.InvalidAmount => CommandRejectionReason.OutOfRange,
            TradeFailure.SlotAlreadyOffered => CommandRejectionReason.ReservationConflict,
            TradeFailure.InventoryFull => CommandRejectionReason.InventoryFull,
            TradeFailure.OfferChanged or TradeFailure.EmptySlot => CommandRejectionReason.InvalidState,
            _ => CommandRejectionReason.InvalidState,
        };

    private static bool StaffBlocked(World world, EntityHandle handle) =>
        world.Has<PlayerProfile>(handle)
        && StaffCharacterFlags.HasCannotTradeOrDrop(world.Read<PlayerProfile>(handle).StaffFlags);

    private static void RejectStaff(in SystemContext context, EntityHandle actor, uint sequence, Tick tick) =>
        context.Events?.Emit(
            new CommandRejectedEvent(
                actor,
                sequence,
                CommandRejectionReason.Custom,
                tick,
                RefusalText.From("ui.refusal.staff_no_trade")
            )
        );

    /// <summary>Emits the structured rejection fact of a command.</summary>
    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason,
        Tick tick
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, tick));

    /// <summary>A commit fact held until the durability port reports the pair stored.</summary>
    /// <param name="Trade">The trade identity the fact belongs to.</param>
    /// <param name="Event">The fact to emit once the pair is durable.</param>
    private readonly record struct PendingTradeEvent(TradeId Trade, TradeCommittedEvent Event);

    private sealed class FactList : IItemHistoryJournal
    {
        public ImmutableArray<ItemHistoryFact>.Builder Facts { get; } = ImmutableArray.CreateBuilder<ItemHistoryFact>();

        public bool TryRecord(in ItemHistoryFact fact)
        {
            Facts.Add(fact);
            return true;
        }
    }
}
