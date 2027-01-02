using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Trade;

namespace CryBits.Gameplay.Server.Trade;

/// <summary>
/// The authoritative trade aggregate of the world coordinator, and the reservation seam the inventory
/// domain consults.
/// </summary>
/// <remarks>
/// <para>
/// A trade session is ephemeral and zone-local (ADR-053): there is exactly one registry per zone, not one
/// per world. Both participants stay in the zone that opened the session, and a disconnect, a zone handoff,
/// a death, or a restart cancels it. Participants are keyed by the durable <see cref="EntityKey"/> so the
/// reservation query answers for an owner identity, while the zone-local <see cref="EntityHandle"/> is
/// carried only so the commit can name both participants in <see cref="TradeCommittedEvent"/> and is never
/// used to address a session. Two zones therefore keep disjoint session pools even when their
/// <see cref="EntityHandle"/> values collide, and zone A cannot cancel or commit zone B's trade.
/// </para>
/// <para>
/// An offer reserves its inventory slot at offer time, not at commit time. The registry implements
/// <see cref="IInventoryReservationQuery"/>, and the composition root must inject that same instance into
/// every system that mutates an inventory: move, drop, sell, equip, and pickup all consult it, so a
/// reserved slot cannot be spent behind the trade.
/// </para>
/// <para>
/// The commit is all-or-nothing:
/// </para>
/// <list type="number">
/// <item><description>Both confirmations and both offer lists are re-validated against the current inventories.</description></item>
/// <item><description>Both next inventories are computed with <see cref="TradeTransfer"/>; any failure cancels with the inventories untouched.</description></item>
/// <item><description>The resulting inventories are journaled through <see cref="ITradeJournal"/>.</description></item>
/// <item><description>Only an accepted journal record produces a <see cref="TradeCommitPlan"/>; a rejected record cancels the session with <see cref="TradeFailure.JournalRejected"/> and moves nothing.</description></item>
/// </list>
/// <para>
/// A committed plan is applied by the caller in one tick: it writes both inventories and then emits the
/// carried <see cref="TradeCommittedEvent"/>. Reservations are released the moment the session leaves the
/// reserving states, and they are never released before the journal accepted the transfer.
/// </para>
/// <para>
/// The registry is deterministic and allocation-free once constructed: sessions, offers, and identity
/// allocation live in fixed pools, and every lookup is a fixed-order linear scan. It reads no wall clock
/// and uses no randomness.
/// </para>
/// </remarks>
public sealed class TradeRegistry : ISlotHolds
{
    /// <summary>The number of offers one participant may make in one session.</summary>
    public const int MaxOffersPerSide = 8;

    /// <summary>The number of concurrent trade sessions the registry holds.</summary>
    public const int SessionCapacity = 256;

    /// <summary>The default seed of the trade identity counter.</summary>
    public const ulong DefaultIdSeed = 1;

    /// <summary>The number of undrained change facts the registry buffers.</summary>
    public const int ChangeCapacity = SessionCapacity * 2;

    private const int NotConfirmedVersion = -1;
    private readonly ITradeJournal _journal;
    private readonly SessionRecord[] _sessions = new SessionRecord[SessionCapacity];
    private readonly TradeChangeFact[] _changes = new TradeChangeFact[ChangeCapacity];
    private ulong _nextTradeId;

    /// <summary>Initializes an empty trade registry.</summary>
    /// <param name="rules">The trade tunables.</param>
    /// <param name="zone">The zone this registry serves. One registry belongs to exactly one zone (ADR-053).</param>
    /// <param name="journal">
    /// The durability port a commit must pass. It is required: an ephemeral host that cannot journal a
    /// transfer must not be able to configure one away, because the commit order depends on the journal
    /// record preceding the inventory writes.
    /// </param>
    /// <param name="idSeed">
    /// The first trade identity value. The coordinator passes a value derived from the world seed so a
    /// replay allocates the same identities; zero starts at <see cref="DefaultIdSeed"/>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="journal"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="zone"/> is <see cref="ZoneId.Empty"/>.</exception>
    public TradeRegistry(TradeRules rules, ZoneId zone, ITradeJournal journal, ulong idSeed = DefaultIdSeed)
    {
        ArgumentNullException.ThrowIfNull(journal);

        if (zone.IsEmpty)
        {
            throw new ArgumentException(
                "A trade registry must belong to exactly one zone; the zone identity must not be empty.",
                nameof(zone)
            );
        }

        Rules = rules;
        Zone = zone;
        _journal = journal;
        _nextTradeId = idSeed == 0 ? DefaultIdSeed : idSeed;
    }

    /// <summary>Gets the zone this registry serves.</summary>
    public ZoneId Zone { get; }

    /// <summary>Gets the tunables the registry applies.</summary>
    public TradeRules Rules { get; }

    /// <summary>Reports whether an accepted trade has reached durable storage.</summary>
    /// <param name="trade">The trade identity.</param>
    /// <returns><see langword="true"/> when the durability port reports the pair stored.</returns>
    /// <remarks>
    /// The trade system uses this to withhold <see cref="TradeCommittedEvent"/> until the server's
    /// persistence worker reports the pair stored instead of merely accepted.
    /// </remarks>
    public bool IsStored(TradeId trade) => _journal.IsStored(trade);

    /// <summary>Whether the trade journal writes a trade's history with the trade.</summary>
    public bool JournalStoresHistory => _journal.StoresHistory;

    /// <summary>
    /// Gets the change facts recorded since the last drain, in mutation order.
    /// </summary>
    /// <remarks>
    /// The span is a view over registry storage and is valid until the next mutation, drain, or clear.
    /// Each fact carries the offers as they were when the transition was recorded.
    /// </remarks>
    public ReadOnlySpan<TradeChangeFact> PendingChanges => _changes.AsSpan(0, PendingChangeCount);

    /// <summary>Gets the number of undrained change facts.</summary>
    public int PendingChangeCount { get; private set; }

    /// <summary>Gets the number of change facts dropped because the fact ring was full.</summary>
    public int DroppedChangeCount { get; private set; }

    /// <summary>Gets the number of active sessions, including finished ones not yet recycled.</summary>
    public int ActiveSessionCount
    {
        get
        {
            var count = 0;
            for (var index = 0; index < SessionCapacity; index++)
            {
                if (_sessions[index].Active)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Determines whether an owner has an unfinished trade session.</summary>
    /// <param name="owner">The durable participant identity.</param>
    /// <returns><see langword="true"/> when the owner is inviting, offering, or confirmed.</returns>
    public bool IsTrading(EntityKey owner) =>
        TryFindSession(owner, out var index) && IsUnfinished(_sessions[index].State);

    private readonly HashSet<(EntityKey Owner, int Slot)> _held = [];

    /// <inheritdoc />
    public void Hold(EntityKey owner, int inventorySlot) => _held.Add((owner, inventorySlot));

    /// <inheritdoc />
    public void ReleaseHeld() => _held.Clear();

    /// <inheritdoc />
    /// <remarks>
    /// The query scans active sessions in slot order and answers <see langword="true"/> only for a slot named
    /// by an offer of an unfinished session. It never allocates, never mutates, and never consults the wall
    /// clock, so it is safe to call from the authoritative tick.
    /// </remarks>
    public bool IsSlotReserved(EntityKey owner, int inventorySlot)
    {
        if (_held.Count > 0 && _held.Contains((owner, inventorySlot)))
        {
            return true;
        }

        if (owner.IsEmpty || (uint)inventorySlot >= InventoryState.Capacity)
        {
            return false;
        }

        for (var index = 0; index < SessionCapacity; index++)
        {
            var session = _sessions[index];

            if (!session.Active || !session.HoldsReservations)
            {
                continue;
            }

            if (session.ParticipantA.Equals(owner) && HasReservedSlot(session.ReservationMaskA, inventorySlot))
            {
                return true;
            }

            if (session.ParticipantB.Equals(owner) && HasReservedSlot(session.ReservationMaskB, inventorySlot))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads the session an owner participates in.</summary>
    /// <param name="owner">The durable participant identity.</param>
    /// <param name="session">The immutable projection when the owner participates in an active session.</param>
    /// <returns><see langword="true"/> when the owner participates in an active session.</returns>
    public bool TryGetSession(EntityKey owner, out TradeSessionView session)
    {
        if (TryFindSession(owner, out var index))
        {
            session = Project(_sessions[index]);
            return true;
        }

        session = default;
        return false;
    }

    /// <summary>Reads a session by its identity.</summary>
    /// <param name="trade">The trade identity.</param>
    /// <param name="session">The immutable projection when the session is active.</param>
    /// <returns><see langword="true"/> when an active session has the identity.</returns>
    public bool TryGetSession(TradeId trade, out TradeSessionView session)
    {
        var index = IndexOf(trade);

        if (index >= 0)
        {
            session = Project(_sessions[index]);
            return true;
        }

        session = default;
        return false;
    }

    /// <summary>Copies every active session projection, in ascending session slot order.</summary>
    /// <param name="destination">The buffer to fill.</param>
    /// <returns>The number of projections copied.</returns>
    public int CollectSessions(Span<TradeSessionView> destination)
    {
        var written = 0;

        for (var index = 0; index < SessionCapacity && written < destination.Length; index++)
        {
            if (!_sessions[index].Active)
            {
                continue;
            }

            destination[written] = Project(_sessions[index]);
            written++;
        }

        return written;
    }

    /// <summary>Reads the offers one participant made in an active session.</summary>
    /// <param name="trade">The trade identity.</param>
    /// <param name="owner">One of the two participant identities.</param>
    /// <returns>
    /// The offers in the order they were made, or an empty span when the session or the participant is not
    /// active. The span aliases registry storage and is valid until the next mutation.
    /// </returns>
    public ReadOnlySpan<TradeOffer> OffersOf(TradeId trade, EntityKey owner)
    {
        var index = IndexOf(trade);
        if (index < 0)
        {
            return [];
        }

        ref var session = ref _sessions[index];

        if (session.ParticipantA.Equals(owner))
        {
            return session.OffersA.AsReadOnlySpan(session.OfferCountA);
        }

        return session.ParticipantB.Equals(owner) ? session.OffersB.AsReadOnlySpan(session.OfferCountB) : [];
    }

    /// <summary>Opens a trade session between two participants.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the inviting participant.</param>
    /// <param name="actorHandle">The zone-local handle of the inviting participant.</param>
    /// <param name="target">The durable identity of the invited participant.</param>
    /// <param name="targetHandle">The zone-local handle of the invited participant.</param>
    /// <param name="failure"><see cref="TradeFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the session was opened.</returns>
    /// <remarks>
    /// A participant can be in one unfinished trade at a time. A session that already committed or
    /// cancelled is recycled here, which bounds the fixed pool without a background sweep.
    /// </remarks>
    public bool TryInvite(
        Tick tick,
        EntityKey actor,
        EntityHandle actorHandle,
        EntityKey target,
        EntityHandle targetHandle,
        out TradeFailure failure
    )
    {
        failure = TradeFailure.InvalidTarget;

        if (actor.IsEmpty || target.IsEmpty || actor.Equals(target) || actorHandle.IsNone || targetHandle.IsNone)
        {
            return false;
        }

        ReleaseFinished(actor);
        ReleaseFinished(target);

        if (IsTrading(actor) || IsTrading(target))
        {
            failure = TradeFailure.AlreadyTrading;
            return false;
        }

        var index = Reserve(out var trade);
        if (index < 0)
        {
            failure = TradeFailure.RegistryFull;
            return false;
        }

        _sessions[index] = new SessionRecord
        {
            Id = trade,
            ParticipantA = actor,
            ParticipantB = target,
            HandleA = actorHandle,
            HandleB = targetHandle,
            State = TradeState.Inviting,
            Failure = TradeFailure.None,
            CancelReason = TradeCancelReason.Command,
            CreatedTick = tick.Value,
            InviteExpiryTick = ExpiryTick(tick, Rules.InviteExpiryTicks),
            LastActivityTick = tick.Value,
            ConfirmedVersionA = NotConfirmedVersion,
            ConfirmedVersionB = NotConfirmedVersion,
            Active = true,
        };

        RecordChange(in _sessions[index], TradeChangeKind.Invited, tick);
        failure = TradeFailure.None;
        return true;
    }

    /// <summary>Accepts an invite, which opens the trade for offers.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the invited player.</param>
    /// <param name="target">The durable identity of the player who invited.</param>
    /// <param name="failure"><see cref="TradeFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the trade is now open.</returns>
    public bool TryAccept(Tick tick, EntityKey actor, EntityKey target, out TradeFailure failure)
    {
        failure = TradeFailure.NoSession;

        if (!TryFindSession(actor, target, out var index))
        {
            return false;
        }

        ref var session = ref _sessions[index];

        if (ExpireIfPending(ref session, tick))
        {
            failure = TradeFailure.InviteExpired;
            return false;
        }

        if (session.State != TradeState.Inviting || !session.ParticipantB.Equals(actor))
        {
            failure = TradeFailure.NotAccepted;
            return false;
        }

        session.State = TradeState.Offering;
        session.LastActivityTick = tick.Value;
        RecordChange(in _sessions[index], TradeChangeKind.Accepted, tick);
        failure = TradeFailure.None;
        return true;
    }

    /// <summary>Adds an offer to the actor's side and reserves its inventory slot.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the offering participant.</param>
    /// <param name="target">The durable identity of the other participant.</param>
    /// <param name="inventory">The actor's current inventory; it is never mutated.</param>
    /// <param name="slot">The zero-based inventory slot to offer from.</param>
    /// <param name="amount">The number of items to offer; positive.</param>
    /// <param name="failure"><see cref="TradeFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the offer was recorded and the slot reserved.</returns>
    public bool TryOffer(
        Tick tick,
        EntityKey actor,
        EntityKey target,
        in InventoryState inventory,
        int slot,
        int amount,
        out TradeFailure failure
    )
    {
        failure = TradeFailure.NoSession;

        if (!TryFindSession(actor, target, out var index))
        {
            return false;
        }

        ref var session = ref _sessions[index];

        if (!IsUnfinished(session.State))
        {
            failure = TradeFailure.SessionClosed;
            return false;
        }

        if (ExpireIfPending(ref session, tick))
        {
            failure = TradeFailure.InviteExpired;
            return false;
        }

        if (ExpireIfStale(ref session, tick))
        {
            failure = TradeFailure.OfferExpired;
            return false;
        }

        if (session.State == TradeState.Inviting)
        {
            failure = TradeFailure.NotAccepted;
            return false;
        }

        if ((uint)slot >= InventoryState.Capacity)
        {
            failure = TradeFailure.SlotOutOfRange;
            return false;
        }

        if (amount <= 0)
        {
            failure = TradeFailure.InvalidAmount;
            return false;
        }

        var stack = inventory.GetSlot(slot);
        if (stack.IsEmpty)
        {
            failure = TradeFailure.EmptySlot;
            return false;
        }

        if (stack.Amount < amount)
        {
            failure = TradeFailure.OfferChanged;
            return false;
        }

        var isA = session.ParticipantA.Equals(actor);
        ref var offers = ref (isA ? ref session.OffersA : ref session.OffersB);
        var count = isA ? session.OfferCountA : session.OfferCountB;

        if (count >= MaxOffersPerSide)
        {
            failure = TradeFailure.RegistryFull;
            return false;
        }

        if (HasOffer(offers, count, slot))
        {
            failure = TradeFailure.SlotAlreadyOffered;
            return false;
        }

        offers[count] = new TradeOffer(slot, stack.Item, amount);

        if (isA)
        {
            session.OfferCountA = count + 1;
            session.ReservationMaskA |= SlotMask(slot);
        }
        else
        {
            session.OfferCountB = count + 1;
            session.ReservationMaskB |= SlotMask(slot);
        }

        session.LastActivityTick = tick.Value;
        session.Version++;
        session.ConfirmedVersionA = NotConfirmedVersion;
        session.ConfirmedVersionB = NotConfirmedVersion;
        session.State = TradeState.Offering;
        RecordChange(in _sessions[index], TradeChangeKind.OfferChanged, tick);
        failure = TradeFailure.None;
        return true;
    }

    /// <summary>Confirms the actor's side of the current offer version.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the confirming participant.</param>
    /// <param name="target">The durable identity of the other participant.</param>
    /// <param name="failure"><see cref="TradeFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the confirmation was recorded or already held.</returns>
    /// <remarks>
    /// A confirmation names the offer version it saw. An offer by either side bumps the version and clears
    /// both confirmations, so a previous confirmation can never complete a newer offer set. The session
    /// reaches <see cref="TradeState.Confirmed"/> only when both sides confirmed the same version.
    /// </remarks>
    public bool TryConfirm(Tick tick, EntityKey actor, EntityKey target, out TradeFailure failure) =>
        TryConfirm(tick, actor, target, -1, out failure);

    /// <summary>Confirms the actor's side of one named offer version.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the confirming participant.</param>
    /// <param name="target">The durable identity of the other participant.</param>
    /// <param name="offerVersion">
    /// The offer version the confirming client saw, or negative to confirm the current version.
    /// </param>
    /// <param name="failure"><see cref="TradeFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns>
    /// <see langword="true"/> when the confirmation was recorded; <see langword="false"/> when the
    /// session is gone, expired, closed, or the named version is no longer the current one.
    /// </returns>
    /// <remarks>
    /// A client that confirms an offer set the other side has already replaced is refused with
    /// <see cref="TradeFailure.OfferChanged"/> and confirms nothing. That keeps a late confirmation from
    /// committing a newer offer set the player never saw.
    /// </remarks>
    public bool TryConfirm(Tick tick, EntityKey actor, EntityKey target, int offerVersion, out TradeFailure failure)
    {
        failure = TradeFailure.NoSession;

        if (!TryFindSession(actor, target, out var index))
        {
            return false;
        }

        ref var session = ref _sessions[index];

        if (!IsUnfinished(session.State))
        {
            failure = TradeFailure.SessionClosed;
            return false;
        }

        if (ExpireIfPending(ref session, tick))
        {
            failure = TradeFailure.InviteExpired;
            return false;
        }

        if (ExpireIfStale(ref session, tick))
        {
            failure = TradeFailure.OfferExpired;
            return false;
        }

        if (session.State == TradeState.Inviting)
        {
            failure = TradeFailure.NotAccepted;
            return false;
        }

        if (offerVersion >= 0 && offerVersion != session.Version)
        {
            failure = TradeFailure.OfferChanged;
            return false;
        }

        session.LastActivityTick = tick.Value;

        if (session.ParticipantA.Equals(actor))
        {
            session.ConfirmedVersionA = session.Version;
        }
        else
        {
            session.ConfirmedVersionB = session.Version;
        }

        if (
            session.ConfirmedVersionA == session.Version
            && session.ConfirmedVersionB == session.Version
            && session.Version >= 0
        )
        {
            session.State = TradeState.Confirmed;
        }

        RecordChange(in _sessions[index], TradeChangeKind.Confirmed, tick);
        failure = TradeFailure.None;
        return true;
    }

    /// <summary>Cancels the session an actor participates in.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the cancelling participant.</param>
    /// <param name="target">The durable identity of the other participant.</param>
    /// <param name="failure"><see cref="TradeFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the session was cancelled.</returns>
    public bool TryCancel(Tick tick, EntityKey actor, EntityKey target, out TradeFailure failure)
    {
        failure = TradeFailure.NoSession;

        if (!TryFindSession(actor, target, out var index))
        {
            return false;
        }

        if (_sessions[index].State is TradeState.Committed or TradeState.Cancelled)
        {
            failure = TradeFailure.SessionClosed;
            return false;
        }

        Cancel(index, TradeFailure.None, TradeCancelReason.Command, tick);
        failure = TradeFailure.None;
        return true;
    }

    /// <summary>Cancels every unfinished session a participant is in.</summary>
    /// <param name="participant">The durable participant identity.</param>
    /// <param name="reason">The lifecycle reason for the cancellation.</param>
    /// <param name="tick">The authoritative tick.</param>
    /// <returns>The number of sessions cancelled.</returns>
    /// <remarks>
    /// The coordinator calls this on disconnect, on a death, on a failed zone transfer, and on restart. A
    /// cancelled session releases its reservations and leaves both inventories untouched, so the items never
    /// move.
    /// </remarks>
    public int CancelFor(EntityKey participant, TradeCancelReason reason, Tick tick)
    {
        var cancelled = 0;

        for (var index = 0; index < SessionCapacity; index++)
        {
            var session = _sessions[index];

            if (!session.Active || !IsUnfinished(session.State))
            {
                continue;
            }

            if (session.ParticipantA.Equals(participant) || session.ParticipantB.Equals(participant))
            {
                Cancel(index, TradeFailure.None, reason, tick);
                cancelled++;
            }
        }

        return cancelled;
    }

    /// <summary>Cancels every unfinished session.</summary>
    /// <param name="reason">The lifecycle reason for the cancellation.</param>
    /// <param name="tick">The authoritative tick.</param>
    /// <returns>The number of sessions cancelled.</returns>
    /// <remarks>
    /// A restart cannot preserve an ephemeral session, so the new process starts clean. This method is also
    /// the safe teardown path for a host that stops a world without committing anything.
    /// </remarks>
    public int CancelAll(TradeCancelReason reason, Tick tick)
    {
        var cancelled = 0;

        for (var index = 0; index < SessionCapacity; index++)
        {
            if (!_sessions[index].Active || !IsUnfinished(_sessions[index].State))
            {
                continue;
            }

            Cancel(index, TradeFailure.None, reason, tick);
            cancelled++;
        }

        return cancelled;
    }

    /// <summary>Runs the deterministic maintenance of one tick: expiry and finished-session recycling.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <returns>
    /// The number of transitions applied: expired invites, expired offer sets, and recycled finished sessions.
    /// </returns>
    /// <remarks>
    /// A session slot is never leaked. A committed or cancelled session stays readable for
    /// <see cref="TradeRules.FinishedRetentionTicks"/> ticks and is then cleared here, so a long-lived server
    /// cannot exhaust the fixed pool with finished sessions. A session that is still open is cancelled first
    /// when its invite or offer deadline passed, which releases its reservations in the same pass.
    /// </remarks>
    public int Advance(Tick tick)
    {
        var transitions = 0;

        for (var index = 0; index < SessionCapacity; index++)
        {
            ref var session = ref _sessions[index];

            if (!session.Active)
            {
                continue;
            }

            if (session.State == TradeState.Inviting && ExpireIfPending(ref session, tick))
            {
                transitions++;
                continue;
            }

            if (IsUnfinished(session.State) && ExpireIfStale(ref session, tick))
            {
                transitions++;
                continue;
            }

            if (IsFinished(session.State) && RecycleIfExpired(ref session, tick))
            {
                transitions++;
            }
        }

        return transitions;
    }

    /// <summary>Validates, journals, and prepares the commit of a both-confirmed session.</summary>
    /// <param name="content">The pinned content snapshot that resolves the stack caps.</param>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="trade">The trade identity.</param>
    /// <param name="inventoryA">The current inventory of <see cref="TradeSessionView.ParticipantA"/>.</param>
    /// <param name="inventoryB">The current inventory of <see cref="TradeSessionView.ParticipantB"/>.</param>
    /// <param name="plan">The validated transfer to apply when the method returns <see langword="true"/>.</param>
    /// <param name="failure"><see cref="TradeFailure.None"/> on success; otherwise the reason the trade cancelled.</param>
    /// <param name="equipmentA">The current equipment of the first participant, for the journal.</param>
    /// <param name="equipmentB">The current equipment of the second participant, for the journal.</param>
    /// <param name="history">The history facts of the trade, carried to the journal.</param>
    /// <returns><see langword="true"/> when the journal accepted the transfer and the plan may be applied.</returns>
    /// <remarks>
    /// <para>
    /// A stale offer (a slot that changed since the offer was made) or a receiver without unreserved room
    /// cancels the session rather than committing a different trade. A journal rejection also cancels,
    /// with <see cref="TradeFailure.JournalRejected"/>, and no inventory is written on any of those paths.
    /// </para>
    /// <para>
    /// The caller applies the plan in the same tick: it writes both inventories and emits
    /// <see cref="TradeCommitPlan.Event"/>. There is no failure path between those steps.
    /// </para>
    /// </remarks>
    public bool TryCommit(
        ContentSnapshot content,
        Tick tick,
        TradeId trade,
        in InventoryState inventoryA,
        in InventoryState inventoryB,
        out TradeCommitPlan plan,
        out TradeFailure failure,
        EquipmentState? equipmentA = null,
        EquipmentState? equipmentB = null,
        ImmutableArray<ItemHistoryFact> history = default
    )
    {
        ArgumentNullException.ThrowIfNull(content);

        plan = default;
        failure = TradeFailure.NoSession;

        var index = IndexOf(trade);
        if (index < 0)
        {
            return false;
        }

        ref var session = ref _sessions[index];

        if (session.State == TradeState.Committed)
        {
            failure = TradeFailure.SessionClosed;
            return false;
        }

        if (
            session.State != TradeState.Confirmed
            || session.ConfirmedVersionA != session.Version
            || session.ConfirmedVersionB != session.Version
        )
        {
            failure = TradeFailure.NotConfirmed;
            return false;
        }

        // Nothing offered means nothing to transfer or journal. Refusing it keeps the journal for real
        // transfers and gives the client a clear reason instead of a silent no-op "commit".
        if (session.OfferCountA == 0 && session.OfferCountB == 0)
        {
            Cancel(index, TradeFailure.NoOffers, TradeCancelReason.Command, tick);
            failure = TradeFailure.NoOffers;
            return false;
        }

        session.State = TradeState.Committing;

        var workingA = inventoryA;
        var workingB = inventoryB;

        for (var offerIndex = 0; offerIndex < session.OfferCountA; offerIndex++)
        {
            var offer = session.OffersA[offerIndex];

            if (!TradeTransfer.TryExtract(workingA, offer.Slot, offer.Item, offer.Amount, out workingA))
            {
                Cancel(index, TradeFailure.OfferChanged, TradeCancelReason.Command, tick);
                failure = TradeFailure.OfferChanged;
                return false;
            }
        }

        for (var offerIndex = 0; offerIndex < session.OfferCountB; offerIndex++)
        {
            var offer = session.OffersB[offerIndex];

            if (!TradeTransfer.TryExtract(workingB, offer.Slot, offer.Item, offer.Amount, out workingB))
            {
                Cancel(index, TradeFailure.OfferChanged, TradeCancelReason.Command, tick);
                failure = TradeFailure.OfferChanged;
                return false;
            }
        }

        var receivingReservations = new CommitReservations(this, session.Id);

        if (
            !DepositAll(
                content,
                ref workingB,
                session.OffersA,
                session.OfferCountA,
                session.ParticipantB,
                receivingReservations
            )
            || !DepositAll(
                content,
                ref workingA,
                session.OffersB,
                session.OfferCountB,
                session.ParticipantA,
                receivingReservations
            )
        )
        {
            Cancel(index, TradeFailure.InventoryFull, TradeCancelReason.Command, tick);
            failure = TradeFailure.InventoryFull;
            return false;
        }

        var entry = new TradeJournalEntry(
            session.Id,
            tick,
            session.ParticipantA,
            session.ParticipantB,
            workingA,
            workingB
        )
        {
            EquipmentA = equipmentA,
            EquipmentB = equipmentB,
            History = history.IsDefault ? [] : history,
        };

        if (!_journal.TryRecord(entry))
        {
            Cancel(index, TradeFailure.JournalRejected, TradeCancelReason.Command, tick);
            failure = TradeFailure.JournalRejected;
            return false;
        }

        var committedTrade = session.Id;
        var participantA = session.ParticipantA;
        var participantB = session.ParticipantB;
        var committedEvent = new TradeCommittedEvent(
            session.HandleA,
            session.HandleB,
            participantA,
            participantB,
            tick
        );

        session.State = TradeState.Committed;
        session.Failure = TradeFailure.None;
        session.OfferCountA = 0;
        session.OfferCountB = 0;
        session.OffersA = default;
        session.OffersB = default;
        session.ReservationMaskA = 0;
        session.ReservationMaskB = 0;
        session.ConfirmedVersionA = NotConfirmedVersion;
        session.ConfirmedVersionB = NotConfirmedVersion;
        session.FinishedTick = tick.Value;

        plan = new TradeCommitPlan(committedTrade, participantA, participantB, workingA, workingB, committedEvent);
        failure = TradeFailure.None;
        return true;
    }

    /// <summary>Deposits every offer of one side into the other side's working inventory.</summary>
    private static bool DepositAll(
        ContentSnapshot content,
        ref InventoryState destination,
        in TradeOfferBuffer offers,
        int count,
        EntityKey owner,
        CommitReservations reservations
    )
    {
        for (var index = 0; index < count; index++)
        {
            var offer = offers[index];

            if (
                !TradeTransfer.TryDeposit(
                    content,
                    destination,
                    offer.Item,
                    offer.Amount,
                    reservations,
                    owner,
                    out destination
                )
            )
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Answers reservations while excluding the trade that is currently committing.</summary>
    /// <remarks>
    /// The receiver's own offered slots were emptied inside the commit plan, so they may receive the incoming
    /// stack; every other session's reservations still apply. The query is a struct so the commit stays
    /// allocation-free, and it is private so no caller outside the trade domain can bypass a reservation.
    /// </remarks>
    private readonly struct CommitReservations : IInventoryReservationQuery
    {
        private readonly TradeRegistry _registry;
        private readonly TradeId _released;

        /// <summary>Creates a query that ignores one committing session.</summary>
        /// <param name="registry">The registry that owns the reservations.</param>
        /// <param name="released">The trade identity whose reservations are being consumed.</param>
        public CommitReservations(TradeRegistry registry, TradeId released)
        {
            _registry = registry;
            _released = released;
        }

        /// <inheritdoc />
        public bool IsSlotReserved(EntityKey owner, int inventorySlot) =>
            _registry.IsSlotReservedOutside(owner, inventorySlot, _released);
    }

    /// <summary>Answers whether a slot is reserved by a session other than the excluded trade.</summary>
    private bool IsSlotReservedOutside(EntityKey owner, int inventorySlot, TradeId excluded)
    {
        if (owner.IsEmpty || (uint)inventorySlot >= InventoryState.Capacity)
        {
            return false;
        }

        for (var index = 0; index < SessionCapacity; index++)
        {
            var session = _sessions[index];

            if (!session.Active || !session.HoldsReservations || session.Id.Equals(excluded))
            {
                continue;
            }

            if (session.ParticipantA.Equals(owner) && HasReservedSlot(session.ReservationMaskA, inventorySlot))
            {
                return true;
            }

            if (session.ParticipantB.Equals(owner) && HasReservedSlot(session.ReservationMaskB, inventorySlot))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Recycles a finished session a participant still points at.</summary>
    private void ReleaseFinished(EntityKey participant)
    {
        for (var index = 0; index < SessionCapacity; index++)
        {
            var session = _sessions[index];

            if (!session.Active || IsUnfinished(session.State))
            {
                continue;
            }

            if (session.ParticipantA.Equals(participant) || session.ParticipantB.Equals(participant))
            {
                _sessions[index] = default;
            }
        }
    }

    /// <summary>Moves a session to <see cref="TradeState.Cancelled"/> and releases its reservations.</summary>
    private void Cancel(int index, TradeFailure failure, TradeCancelReason reason, Tick tick) =>
        Finish(ref _sessions[index], failure, reason, tick);

    /// <summary>Expires a still-inviting session whose deadline has arrived.</summary>
    private bool ExpireIfPending(ref SessionRecord session, Tick tick)
    {
        if (session.State != TradeState.Inviting || tick.Value < session.InviteExpiryTick)
        {
            return false;
        }

        Finish(ref session, TradeFailure.InviteExpired, TradeCancelReason.InviteExpired, tick);
        return true;
    }

    /// <summary>Expires an open offer set that was idle past the offer timeout.</summary>
    private bool ExpireIfStale(ref SessionRecord session, Tick tick)
    {
        if (session.State is not (TradeState.Offering or TradeState.Confirmed))
        {
            return false;
        }

        if (tick.Value - session.LastActivityTick < Rules.OfferTimeoutTicks)
        {
            return false;
        }

        Finish(ref session, TradeFailure.OfferExpired, TradeCancelReason.Timeout, tick);
        return true;
    }

    /// <summary>Recycles a finished session once its retention has elapsed.</summary>
    private bool RecycleIfExpired(ref SessionRecord session, Tick tick)
    {
        if (tick.Value - session.FinishedTick < Rules.FinishedRetentionTicks)
        {
            return false;
        }

        session = default;
        return true;
    }

    /// <summary>Moves a session to a terminal cancelled state and releases every reservation.</summary>
    private void Finish(ref SessionRecord session, TradeFailure failure, TradeCancelReason reason, Tick tick)
    {
        session.State = TradeState.Cancelled;
        session.Failure = failure;
        session.CancelReason = reason;
        session.OfferCountA = 0;
        session.OfferCountB = 0;
        session.OffersA = default;
        session.OffersB = default;
        session.ReservationMaskA = 0;
        session.ReservationMaskB = 0;
        session.ConfirmedVersionA = NotConfirmedVersion;
        session.ConfirmedVersionB = NotConfirmedVersion;
        session.FinishedTick = tick.Value;

        var kind = reason switch
        {
            TradeCancelReason.InviteExpired or TradeCancelReason.Timeout => TradeChangeKind.Expired,
            TradeCancelReason.Command => TradeChangeKind.Cancelled,
            _ => TradeChangeKind.Closed,
        };

        RecordChange(in session, kind, tick);
    }

    /// <summary>Appends one visible transition fact, dropping the oldest when the ring is full.</summary>
    /// <param name="session">The session whose state just changed.</param>
    /// <param name="kind">The visible change kind.</param>
    /// <param name="tick">The authoritative tick.</param>
    private void RecordChange(in SessionRecord session, TradeChangeKind kind, Tick tick)
    {
        if (PendingChangeCount == ChangeCapacity)
        {
            for (var index = 1; index < ChangeCapacity; index++)
            {
                _changes[index - 1] = _changes[index];
            }

            PendingChangeCount--;
            DroppedChangeCount++;
        }

        var confirmedA = session.Version >= 0 && session.ConfirmedVersionA == session.Version;
        var confirmedB = session.Version >= 0 && session.ConfirmedVersionB == session.Version;
        SnapshotOffers(session.OffersA, session.OfferCountA, out var offersA, out var offerCountA);
        SnapshotOffers(session.OffersB, session.OfferCountB, out var offersB, out var offerCountB);
        _changes[PendingChangeCount] = new TradeChangeFact(
            session.Id,
            session.ParticipantA,
            session.ParticipantB,
            kind,
            session.Version,
            confirmedA,
            confirmedB,
            offersA,
            offersB,
            offerCountA,
            offerCountB,
            tick
        );
        PendingChangeCount++;
    }

    /// <summary>Copies one side's offers into immutable event storage at record time.</summary>
    /// <param name="offers">The session's inline offer storage.</param>
    /// <param name="count">The number of valid offers.</param>
    /// <param name="snapshot">The copied offers.</param>
    /// <param name="snapshotCount">The number of valid copied offers.</param>
    private static void SnapshotOffers(
        in TradeOfferBuffer offers,
        int count,
        out TradeOfferList snapshot,
        out int snapshotCount
    )
    {
        snapshot = default;
        snapshotCount = Math.Min(count, TradeUpdatedEvent.MaxOffersPerSide);

        for (var index = 0; index < snapshotCount; index++)
        {
            var offer = offers[index];
            snapshot[index] = new TradeOfferSnapshot(offer.Slot, offer.Item.Value, offer.Amount);
        }
    }

    /// <summary>Moves the buffered change facts to a caller-owned buffer, keeping the rest.</summary>
    /// <param name="destination">The buffer to fill.</param>
    /// <returns>The number of facts copied.</returns>
    public int DrainPendingChanges(Span<TradeChangeFact> destination)
    {
        var count = Math.Min(PendingChangeCount, destination.Length);

        for (var index = 0; index < count; index++)
        {
            destination[index] = _changes[index];
        }

        PendingChangeCount -= count;

        for (var index = 0; index < PendingChangeCount; index++)
        {
            _changes[index] = _changes[index + count];
        }

        return count;
    }

    /// <summary>Clears the buffered change facts.</summary>
    public void ClearPendingChanges() => PendingChangeCount = 0;

    /// <summary>Finds the active session two participants share.</summary>
    private bool TryFindSession(EntityKey actor, EntityKey target, out int index)
    {
        for (var candidate = 0; candidate < SessionCapacity; candidate++)
        {
            var session = _sessions[candidate];

            if (!session.Active)
            {
                continue;
            }

            var forward = session.ParticipantA.Equals(actor) && session.ParticipantB.Equals(target);
            var backward = session.ParticipantA.Equals(target) && session.ParticipantB.Equals(actor);

            if (forward || backward)
            {
                index = candidate;
                return true;
            }
        }

        index = -1;
        return false;
    }

    /// <summary>Finds an active session one participant belongs to, preferring an unfinished one.</summary>
    private bool TryFindSession(EntityKey participant, out int index)
    {
        var finished = -1;

        for (var candidate = 0; candidate < SessionCapacity; candidate++)
        {
            var session = _sessions[candidate];

            if (!session.Active)
            {
                continue;
            }

            if (!session.ParticipantA.Equals(participant) && !session.ParticipantB.Equals(participant))
            {
                continue;
            }

            if (IsUnfinished(session.State))
            {
                index = candidate;
                return true;
            }

            if (finished < 0)
            {
                finished = candidate;
            }
        }

        index = finished;
        return finished >= 0;
    }

    /// <summary>Finds an active session by identity.</summary>
    private int IndexOf(TradeId trade)
    {
        for (var candidate = 0; candidate < SessionCapacity; candidate++)
        {
            if (_sessions[candidate].Active && _sessions[candidate].Id.Equals(trade))
            {
                return candidate;
            }
        }

        return -1;
    }

    /// <summary>Reserves a free session slot and allocates its deterministic identity.</summary>
    private int Reserve(out TradeId trade)
    {
        for (var candidate = 0; candidate < SessionCapacity; candidate++)
        {
            if (_sessions[candidate].Active)
            {
                continue;
            }

            _sessions[candidate] = default;
            _sessions[candidate].Id = new TradeId(_nextTradeId);
            _sessions[candidate].Active = true;
            _nextTradeId++;
            trade = _sessions[candidate].Id;
            return candidate;
        }

        trade = TradeId.Empty;
        return -1;
    }

    /// <summary>Projects one session into its immutable view.</summary>
    private static TradeSessionView Project(in SessionRecord session) =>
        new(
            session.Id,
            session.ParticipantA,
            session.ParticipantB,
            session.HandleA,
            session.HandleB,
            session.State,
            session.Failure,
            session.CancelReason,
            session.OfferCountA,
            session.OfferCountB,
            session.Version,
            session.ConfirmedVersionA == session.Version && session.Version >= 0,
            session.ConfirmedVersionB == session.Version && session.Version >= 0,
            session.CreatedTick,
            session.InviteExpiryTick,
            session.Active
        );

    /// <summary>Determines whether a session state accepts offers and confirmations.</summary>
    private static bool IsUnfinished(TradeState state) =>
        state is TradeState.Inviting or TradeState.Offering or TradeState.Confirmed;

    /// <summary>Determines whether a session state is terminal.</summary>
    private static bool IsFinished(TradeState state) => state is TradeState.Committed or TradeState.Cancelled;

    /// <summary>Builds the reservation bit of one inventory slot.</summary>
    /// <param name="slot">The zero-based inventory slot, smaller than <see cref="InventoryState.Capacity"/>.</param>
    /// <returns>The single-bit mask of the slot.</returns>
    /// <remarks>
    /// The mask holds the reservation state of one participant's thirty slots, so a slot query is one
    /// bit test per active session instead of a scan of the session's offer list.
    /// </remarks>
    private static ulong SlotMask(int slot)
    {
        if ((uint)slot >= 64)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slot),
                slot,
                "A trade reservation mask supports inventory slots 0..63."
            );
        }

        return 1UL << slot;
    }

    /// <summary>Determines whether a reservation mask names one slot.</summary>
    private static bool HasReservedSlot(ulong mask, int slot) => (mask & SlotMask(slot)) != 0;

    /// <summary>Determines whether one offer list already names a slot.</summary>
    private static bool HasOffer(in TradeOfferBuffer offers, int count, int slot)
    {
        for (var index = 0; index < count; index++)
        {
            if (offers[index].Slot == slot)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Computes an invite deadline from a tick and a positive tick lifetime.</summary>
    private static long ExpiryTick(Tick tick, int ticks) =>
        tick.Value > long.MaxValue - ticks ? long.MaxValue : tick.Value + ticks;

    /// <summary>One trade session: participants, offers, confirmations, and lifecycle state.</summary>
    private struct SessionRecord
    {
        public TradeId Id;
        public EntityKey ParticipantA;
        public EntityKey ParticipantB;
        public EntityHandle HandleA;
        public EntityHandle HandleB;
        public TradeOfferBuffer OffersA;
        public TradeOfferBuffer OffersB;
        public int OfferCountA;
        public int OfferCountB;
        public int Version;
        public int ConfirmedVersionA;
        public int ConfirmedVersionB;
        public ulong ReservationMaskA;
        public ulong ReservationMaskB;
        public TradeState State;
        public TradeFailure Failure;
        public TradeCancelReason CancelReason;
        public long CreatedTick;
        public long InviteExpiryTick;
        public long LastActivityTick;
        public long FinishedTick;
        public bool Active;

        /// <summary>Gets a value indicating whether the session still reserves the offered slots.</summary>
        public readonly bool HoldsReservations =>
            State is TradeState.Offering or TradeState.Confirmed or TradeState.Committing;
    }
}
