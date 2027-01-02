using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Trade;

namespace CryBits.Gameplay.Server.Tests.Trade;

/// <summary>
/// Covers the trade aggregate: reservations, both-sided commit conservation, journal failure, stale
/// confirmation, cancellation, expiry, and concurrent trade attempts.
/// </summary>
public sealed class TradeRegistryTests
{
    private static readonly EntityKey A = DomainTestKit.Key(1);
    private static readonly EntityKey B = DomainTestKit.Key(2);
    private static readonly EntityKey C = DomainTestKit.Key(3);
    private static readonly EntityHandle HandleA = new(0, 1);
    private static readonly EntityHandle HandleB = new(1, 1);
    private static readonly EntityHandle HandleC = new(2, 1);
    private static readonly EntityKey D = DomainTestKit.Key(4);
    private static readonly EntityHandle HandleD = new(3, 1);

    /// <summary>An invite opens a session that reserves nothing until an offer is made.</summary>
    [Fact]
    public void Invite_opens_a_session_without_reservations()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();

        Assert.True(registry.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out var failure));
        Assert.Equal(TradeFailure.None, failure);
        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Inviting, session.State);
        Assert.True(session.HasParticipant(B));
        Assert.Equal(HandleA, session.HandleOf(A));
        Assert.True(registry.IsTrading(A));
        Assert.True(registry.IsTrading(B));
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.Empty(journal.Entries);
    }

    /// <summary>Nothing moves towards a trade before the invited player says yes.</summary>
    [Fact]
    public void Only_the_invited_player_accepts_and_offers_wait_for_it()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventory = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        Assert.True(registry.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out _));

        Assert.False(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 0, 5, out var offer));
        Assert.Equal(TradeFailure.NotAccepted, offer);
        Assert.False(registry.TryConfirm(DomainTestKit.At(1), B, A, out var confirm));
        Assert.Equal(TradeFailure.NotAccepted, confirm);
        Assert.False(registry.TryAccept(DomainTestKit.At(1), A, B, out var own));
        Assert.Equal(TradeFailure.NotAccepted, own);

        Assert.True(registry.TryAccept(DomainTestKit.At(2), B, A, out _));
        Assert.True(registry.TryOffer(DomainTestKit.At(3), A, B, inventory, 0, 5, out _));
    }

    /// <summary>An offer reserves exactly the offered slot of the offering participant.</summary>
    [Fact]
    public void Offer_reserves_the_offered_slot()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventory = DomainTestKit.Inventory((InventoryTestKit.Gold, 10), (InventoryTestKit.Sword, 1));
        OpenSession(registry);

        Assert.True(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 0, 5, out var failure));
        Assert.Equal(TradeFailure.None, failure);

        Assert.True(registry.IsSlotReserved(A, 0));
        Assert.False(registry.IsSlotReserved(A, 1));
        Assert.False(registry.IsSlotReserved(B, 0));

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Offering, session.State);
        Assert.Equal(1, session.OfferCountA);
        Assert.Equal(0, session.OfferCountB);

        var offers = registry.OffersOf(session.Id, A);
        Assert.Single(offers.ToArray());
        Assert.Equal(new TradeOffer(0, InventoryTestKit.Gold, 5), offers[0]);
    }

    /// <summary>Recorded change facts snapshot both offer sides when the transition happens.</summary>
    [Fact]
    public void Change_facts_snapshot_offers_at_record_time()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        OpenSession(registry);

        Assert.True(registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 5, out _));
        Assert.True(registry.TryOffer(DomainTestKit.At(2), B, A, inventoryB, 0, 1, out _));

        var facts = registry.PendingChanges.ToArray();
        Assert.Equal(4, facts.Length);

        var firstOffer = facts[2];
        Assert.Equal(TradeChangeKind.OfferChanged, firstOffer.Kind);
        Assert.Equal(1, firstOffer.Version);
        Assert.Equal(1, firstOffer.OfferCountA);
        Assert.Equal(0, firstOffer.OfferCountB);
        Assert.Equal(5, firstOffer.OffersA[0].Amount);
        Assert.Equal(InventoryTestKit.Gold.Value, firstOffer.OffersA[0].Item);
        Assert.Equal(1, firstOffer.Tick.Value);

        var secondOffer = facts[3];
        Assert.Equal(TradeChangeKind.OfferChanged, secondOffer.Kind);
        Assert.Equal(2, secondOffer.Version);
        Assert.Equal(1, secondOffer.OfferCountA);
        Assert.Equal(1, secondOffer.OfferCountB);
        Assert.Equal(1, secondOffer.OffersB[0].Amount);
        Assert.Equal(InventoryTestKit.Sword.Value, secondOffer.OffersB[0].Item);

        Assert.True(registry.TryCancel(DomainTestKit.At(3), A, B, out _));
        var cancelled = registry.PendingChanges[^1];
        Assert.Equal(TradeChangeKind.Cancelled, cancelled.Kind);
        Assert.Equal(0, cancelled.OfferCountA);
        Assert.Equal(0, cancelled.OfferCountB);
    }

    /// <summary>One slot can be offered at most once per participant.</summary>
    [Fact]
    public void A_second_offer_from_the_same_slot_is_rejected()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventory = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 0, 4, out _);

        Assert.False(registry.TryOffer(DomainTestKit.At(2), A, B, inventory, 0, 4, out var failure));
        Assert.Equal(TradeFailure.SlotAlreadyOffered, failure);
        Assert.Single(registry.OffersOf(SessionOf(registry, A), A).ToArray());
    }

    /// <summary>An offer larger than the slot, an empty slot, and an invalid amount are rejected.</summary>
    [Fact]
    public void Invalid_offers_are_rejected_without_reservation()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventory = DomainTestKit.Inventory((InventoryTestKit.Gold, 3));
        OpenSession(registry);

        Assert.False(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 0, 4, out var tooMuch));
        Assert.Equal(TradeFailure.OfferChanged, tooMuch);

        Assert.False(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 1, 1, out var empty));
        Assert.Equal(TradeFailure.EmptySlot, empty);

        Assert.False(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 0, 0, out var amount));
        Assert.Equal(TradeFailure.InvalidAmount, amount);

        Assert.False(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, InventoryState.Capacity, 1, out var slot));
        Assert.Equal(TradeFailure.SlotOutOfRange, slot);

        Assert.False(registry.IsSlotReserved(A, 0));
    }

    /// <summary>A both-confirmed commit moves the reserved stacks exactly once and conserves both sides.</summary>
    [Fact]
    public void Commit_transfers_both_sides_and_conserves_items()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryOffer(DomainTestKit.At(1), B, A, inventoryB, 0, 1, out _);

        Assert.True(registry.TryConfirm(DomainTestKit.At(2), A, B, out _));
        Assert.True(registry.TryGetSession(A, out var offering));
        Assert.Equal(TradeState.Offering, offering.State);

        Assert.True(registry.TryConfirm(DomainTestKit.At(2), B, A, out _));
        Assert.True(registry.TryGetSession(A, out var confirmed));
        Assert.Equal(TradeState.Confirmed, confirmed.State);

        Assert.True(
            registry.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(3),
                trade,
                inventoryA,
                inventoryB,
                out var plan,
                out var failure
            )
        );

        Assert.Equal(TradeFailure.None, failure);
        Assert.Equal(InventoryTestKit.Sword, plan.InventoryA.GetSlot(0).Item);
        Assert.Equal(1, plan.InventoryA.GetSlot(0).Amount);
        Assert.Equal(InventoryTestKit.Gold, plan.InventoryB.GetSlot(0).Item);
        Assert.Equal(10, plan.InventoryB.GetSlot(0).Amount);

        Assert.True(registry.TryGetSession(A, out var committed));
        Assert.Equal(TradeState.Committed, committed.State);
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.False(registry.IsSlotReserved(B, 0));
        Assert.False(registry.IsTrading(A));

        Assert.Single(journal.Entries);
        Assert.Equal(plan.InventoryA, journal.Entries[0].InventoryA);
        Assert.Equal(plan.InventoryB, journal.Entries[0].InventoryB);

        Assert.Equal(HandleA, plan.Event.A);
        Assert.Equal(HandleB, plan.Event.B);

        Assert.Equal(10, Count(plan.InventoryA, InventoryTestKit.Gold) + Count(plan.InventoryB, InventoryTestKit.Gold));
        Assert.Equal(
            1,
            Count(plan.InventoryA, InventoryTestKit.Sword) + Count(plan.InventoryB, InventoryTestKit.Sword)
        );
    }

    /// <summary>A journal rejection cancels the trade and leaves both inventories untouched.</summary>
    [Fact]
    public void Journal_failure_is_not_a_commit()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        journal.Accept = false;
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryOffer(DomainTestKit.At(1), B, A, inventoryB, 0, 1, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);

        Assert.False(
            registry.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(3),
                trade,
                inventoryA,
                inventoryB,
                out var plan,
                out var failure
            )
        );

        Assert.Equal(TradeFailure.JournalRejected, failure);
        Assert.False(plan.Event.A.Equals(HandleA));
        Assert.Equal(1, journal.Attempts);
        Assert.Empty(journal.Entries);

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeFailure.JournalRejected, session.Failure);
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.False(registry.IsSlotReserved(B, 0));

        Assert.Equal(10, Count(inventoryA, InventoryTestKit.Gold));
        Assert.Equal(1, Count(inventoryB, InventoryTestKit.Sword));
    }

    /// <summary>An offer after a confirmation makes the earlier confirmation stale.</summary>
    [Fact]
    public void Stale_confirmation_cannot_commit_a_new_offer_version()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1), (InventoryTestKit.Plate, 1));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);

        Assert.True(registry.TryGetSession(A, out var beforeOffer));
        Assert.True(beforeOffer.ConfirmedA);

        registry.TryOffer(DomainTestKit.At(3), B, A, inventoryB, 1, 1, out _);

        Assert.True(registry.TryGetSession(A, out var afterOffer));
        Assert.Equal(TradeState.Offering, afterOffer.State);
        Assert.False(afterOffer.ConfirmedA);
        Assert.False(afterOffer.ConfirmedB);

        registry.TryConfirm(DomainTestKit.At(4), B, A, out _);
        Assert.True(registry.TryGetSession(A, out var halfConfirmed));
        Assert.Equal(TradeState.Offering, halfConfirmed.State);
        Assert.True(halfConfirmed.ConfirmedB);
        Assert.False(halfConfirmed.ConfirmedA);

        Assert.False(
            registry.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(5),
                trade,
                inventoryA,
                inventoryB,
                out _,
                out var failure
            )
        );
        Assert.Equal(TradeFailure.NotConfirmed, failure);
    }

    /// <summary>An offer whose slot changed after confirmation cancels instead of moving a different item.</summary>
    [Fact]
    public void A_changed_offered_slot_cancels_the_commit()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryOffer(DomainTestKit.At(1), B, A, inventoryB, 0, 1, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);

        var changed = inventoryA.WithSlot(0, new ItemStack(InventoryTestKit.Elixir, 1));

        Assert.False(
            registry.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(3),
                trade,
                changed,
                inventoryB,
                out _,
                out var failure
            )
        );

        Assert.Equal(TradeFailure.OfferChanged, failure);
        Assert.Empty(journal.Entries);
        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeFailure.OfferChanged, session.Failure);
        Assert.False(registry.IsSlotReserved(A, 0));
    }

    /// <summary>Cancelling releases every reservation without moving an item.</summary>
    [Fact]
    public void Cancel_releases_reservations()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);

        Assert.True(registry.IsSlotReserved(A, 0));
        Assert.True(registry.TryCancel(DomainTestKit.At(2), A, B, out var failure));
        Assert.Equal(TradeFailure.None, failure);
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.False(registry.IsTrading(A));

        Assert.False(registry.TryCancel(DomainTestKit.At(3), A, B, out var again));
        Assert.Equal(TradeFailure.SessionClosed, again);
    }

    /// <summary>A disconnect cancels the session and releases its reservations.</summary>
    [Fact]
    public void Disconnect_cancels_the_session()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);

        Assert.Equal(1, registry.CancelFor(B, TradeCancelReason.Disconnect, DomainTestKit.At(2)));

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeCancelReason.Disconnect, session.CancelReason);
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.Equal(0, registry.CancelFor(B, TradeCancelReason.Disconnect, DomainTestKit.At(2)));
    }

    /// <summary>A failed zone handoff cancels the session with the handoff reason.</summary>
    [Fact]
    public void Zone_transfer_failure_cancels_the_session()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);

        Assert.Equal(1, registry.CancelFor(A, TradeCancelReason.ZoneTransfer, DomainTestKit.At(2)));

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeCancelReason.ZoneTransfer, session.CancelReason);
        Assert.False(registry.IsSlotReserved(A, 0));
    }

    /// <summary>A restart cancels every unfinished session and leaves a committed one alone.</summary>
    [Fact]
    public void Restart_cancels_the_unfinished_sessions()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));

        var first = OpenSession(registry);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryOffer(DomainTestKit.At(1), B, A, inventoryB, 0, 1, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);
        registry.TryCommit(DomainTestKit.Content(), DomainTestKit.At(3), first, inventoryA, inventoryB, out _, out _);

        Assert.True(registry.TryInvite(DomainTestKit.At(4), A, HandleA, C, HandleC, out _));
        Assert.Equal(1, registry.CancelAll(TradeCancelReason.Restart, DomainTestKit.At(5)));

        Assert.True(registry.TryGetSession(A, out var restarted));
        Assert.Equal(TradeState.Cancelled, restarted.State);
        Assert.Equal(TradeCancelReason.Restart, restarted.CancelReason);
    }

    /// <summary>A participant cannot be in two unfinished trades at once.</summary>
    [Fact]
    public void Concurrent_trade_attempts_are_rejected()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        OpenSession(registry);

        Assert.False(registry.TryInvite(DomainTestKit.At(1), A, HandleA, C, HandleC, out var actorFailure));
        Assert.Equal(TradeFailure.AlreadyTrading, actorFailure);

        Assert.False(registry.TryInvite(DomainTestKit.At(1), C, HandleC, B, HandleB, out var targetFailure));
        Assert.Equal(TradeFailure.AlreadyTrading, targetFailure);

        Assert.Equal(1, registry.ActiveSessionCount);
    }

    /// <summary>A command invite to itself or with an empty handle is rejected.</summary>
    [Fact]
    public void Invalid_invites_are_rejected()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();

        Assert.False(registry.TryInvite(DomainTestKit.At(0), A, HandleA, A, HandleA, out var self));
        Assert.Equal(TradeFailure.InvalidTarget, self);

        Assert.False(registry.TryInvite(DomainTestKit.At(0), A, HandleA, EntityKey.Empty, HandleB, out var emptyKey));
        Assert.Equal(TradeFailure.InvalidTarget, emptyKey);

        Assert.False(registry.TryInvite(DomainTestKit.At(0), A, EntityHandle.None, B, HandleB, out var noHandle));
        Assert.Equal(TradeFailure.InvalidTarget, noHandle);
    }

    /// <summary>An invite expires deterministically and no longer accepts an offer.</summary>
    [Fact]
    public void Invite_expires_on_its_deadline()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry(new TradeRules(inviteExpiryTicks: 5));
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        Assert.True(registry.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out _));

        Assert.Equal(0, registry.Advance(DomainTestKit.At(4)));

        Assert.False(registry.TryOffer(DomainTestKit.At(5), A, B, inventoryA, 0, 10, out var failure));
        Assert.Equal(TradeFailure.InviteExpired, failure);

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeFailure.InviteExpired, session.Failure);
        Assert.False(registry.IsSlotReserved(A, 0));
    }

    /// <summary>A receiver with no unreserved room cancels the commit instead of overwriting a slot.</summary>
    [Fact]
    public void A_full_receiver_cancels_the_commit()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 5));
        var inventoryB = InventoryTestKit.Full(InventoryTestKit.Plate);
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 5, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);

        Assert.False(
            registry.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(3),
                trade,
                inventoryA,
                inventoryB,
                out _,
                out var failure
            )
        );

        Assert.Equal(TradeFailure.InventoryFull, failure);
        Assert.Empty(journal.Entries);
        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(5, Count(inventoryA, InventoryTestKit.Gold));
    }

    /// <summary>Multiple offers stack into unreserved slots and conserve both item kinds.</summary>
    [Fact]
    public void Multiple_offers_stack_and_conserve_items()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 5), (InventoryTestKit.Elixir, 3));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Gold, 20));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 5, out _);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 1, 3, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);

        Assert.True(
            registry.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(3),
                trade,
                inventoryA,
                inventoryB,
                out var plan,
                out var failure
            )
        );
        Assert.Equal(TradeFailure.None, failure);

        // The gold stacks onto B's existing stack; the elixir uses B's first free slot.
        Assert.Equal(25, plan.InventoryB.GetSlot(0).Amount);
        Assert.Equal(InventoryTestKit.Elixir, plan.InventoryB.GetSlot(1).Item);
        Assert.Equal(3, plan.InventoryB.GetSlot(1).Amount);

        Assert.Equal(0, Count(plan.InventoryA, InventoryTestKit.Gold));
        Assert.Equal(0, Count(plan.InventoryA, InventoryTestKit.Elixir));
        Assert.Equal(25, Count(plan.InventoryB, InventoryTestKit.Gold));
        Assert.Equal(3, Count(plan.InventoryB, InventoryTestKit.Elixir));
        Assert.Single(journal.Entries);
    }

    /// <summary>A both-confirmed trade with no offers is rejected and journals nothing.</summary>
    [Fact]
    public void An_empty_trade_is_rejected_without_journaling()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 1));
        var inventoryB = InventoryState.Empty;
        var trade = OpenSession(registry);

        registry.TryConfirm(DomainTestKit.At(1), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(1), B, A, out _);

        Assert.False(
            registry.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(2),
                trade,
                inventoryA,
                inventoryB,
                out var plan,
                out var failure
            )
        );

        Assert.Equal(TradeFailure.NoOffers, failure);
        Assert.False(plan.Event.A.Equals(HandleA));
        Assert.Empty(journal.Entries);
        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeFailure.NoOffers, session.Failure);
    }

    /// <summary>A commit attempt before both confirmations is rejected without cancelling.</summary>
    [Fact]
    public void Commit_before_both_confirmations_is_rejected()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = InventoryState.Empty;
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 5, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);

        Assert.False(
            registry.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(3),
                trade,
                inventoryA,
                inventoryB,
                out _,
                out var failure
            )
        );

        Assert.Equal(TradeFailure.NotConfirmed, failure);
        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Offering, session.State);
        Assert.True(registry.IsSlotReserved(A, 0));
    }

    /// <summary>Finished sessions are recycled after the retention, so the fixed pool never leaks.</summary>
    [Fact]
    public void Finished_sessions_are_recycled_after_retention()
    {
        var rules = new TradeRules(inviteExpiryTicks: 900, offerTimeoutTicks: 900, finishedRetentionTicks: 1);
        var (registry, _) = DomainTestKit.NewTradeRegistry(rules);

        for (var index = 0; index < TradeRegistry.SessionCapacity; index++)
        {
            var actor = DomainTestKit.Key((index * 2) + 1);
            var target = DomainTestKit.Key((index * 2) + 2);
            var actorHandle = new EntityHandle((uint)index, 1);
            var targetHandle = new EntityHandle((uint)index + 1, 1);

            Assert.True(
                registry.TryInvite(DomainTestKit.At(index), actor, actorHandle, target, targetHandle, out var failure)
            );
            Assert.Equal(TradeFailure.None, failure);
            Assert.True(registry.TryCancel(DomainTestKit.At(index), actor, target, out var cancelFailure));
            Assert.Equal(TradeFailure.None, cancelFailure);

            // The retention is one tick, so the finished session of this tick is recycled at the next.
            registry.Advance(DomainTestKit.At(index + 1));
        }

        Assert.Equal(0, registry.ActiveSessionCount);

        Assert.True(
            registry.TryInvite(
                DomainTestKit.At(1000),
                DomainTestKit.Key(2001),
                new EntityHandle(2001, 1),
                DomainTestKit.Key(2002),
                new EntityHandle(2002, 1),
                out var freshFailure
            )
        );
        Assert.Equal(TradeFailure.None, freshFailure);
        Assert.Equal(1, registry.ActiveSessionCount);

        // The recycled pool keeps allocating deterministic identities past the lifetime session count.
        Assert.True(registry.TryGetSession(DomainTestKit.Key(2001), out var session));
        Assert.Equal(new TradeId((TradeRegistry.SessionCapacity * 1UL) + 1), session.Id);
    }

    /// <summary>One registry serves one zone; another zone cannot see, cancel, or commit its session.</summary>
    [Fact]
    public void A_registry_is_scoped_to_one_zone()
    {
        var zoneA = new ZoneId(Guid.Parse("aaaaaaaa-1111-4111-8111-111111111111"));
        var zoneB = new ZoneId(Guid.Parse("bbbbbbbb-2222-4222-8222-222222222222"));
        var (registryA, _) = DomainTestKit.NewTradeRegistry(zone: zoneA);
        var (registryB, journalB) = DomainTestKit.NewTradeRegistry(zone: zoneB);

        Assert.Equal(zoneA, registryA.Zone);
        Assert.Equal(zoneB, registryB.Zone);

        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));

        Assert.True(registryB.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out _));
        Assert.True(registryB.TryAccept(DomainTestKit.At(0), B, A, out _));
        Assert.True(registryB.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _));
        Assert.True(registryB.TryOffer(DomainTestKit.At(1), B, A, inventoryB, 0, 1, out _));

        // The same durable keys are invisible to the other zone's registry, and its reservations are too.
        Assert.Equal(0, registryA.ActiveSessionCount);
        Assert.False(registryA.TryGetSession(A, out _));
        Assert.False(registryA.IsSlotReserved(A, 0));
        Assert.True(registryB.IsSlotReserved(A, 0));

        Assert.False(registryA.TryCancel(DomainTestKit.At(2), A, B, out var cancelFailure));
        Assert.Equal(TradeFailure.NoSession, cancelFailure);

        registryB.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registryB.TryConfirm(DomainTestKit.At(2), B, A, out _);
        Assert.True(registryB.TryGetSession(A, out var zoneBSession));

        Assert.False(
            registryA.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(3),
                zoneBSession.Id,
                inventoryA,
                inventoryB,
                out _,
                out var commitFailure
            )
        );
        Assert.Equal(TradeFailure.NoSession, commitFailure);
        Assert.Empty(journalB.Entries);

        // Zone B still owns a live session that can commit on its own.
        Assert.True(
            registryB.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(3),
                zoneBSession.Id,
                inventoryA,
                inventoryB,
                out _,
                out var zoneBCommit
            )
        );
        Assert.Equal(TradeFailure.None, zoneBCommit);
    }

    /// <summary>An open offer set expires after the offer timeout and releases its reservations.</summary>
    [Fact]
    public void An_open_offer_set_expires_after_the_offer_timeout()
    {
        var rules = new TradeRules(inviteExpiryTicks: 900, offerTimeoutTicks: 5);
        var (registry, _) = DomainTestKit.NewTradeRegistry(rules);
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);

        Assert.True(registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _));
        Assert.True(registry.IsSlotReserved(A, 0));

        Assert.False(registry.TryConfirm(DomainTestKit.At(6), A, B, out var failure));
        Assert.Equal(TradeFailure.OfferExpired, failure);

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeCancelReason.Timeout, session.CancelReason);
        Assert.False(registry.IsSlotReserved(A, 0));
    }

    /// <summary>A confirmation naming an offer the other side replaced is refused as stale.</summary>
    [Fact]
    public void A_late_confirmation_of_an_older_offer_version_is_refused()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1), (InventoryTestKit.Plate, 1));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);

        Assert.True(registry.TryGetSession(A, out var firstVersion));
        Assert.True(firstVersion.ConfirmedA);
        var confirmedVersion = firstVersion.Version;

        // The second offer bumps the version and clears both confirmations.
        registry.TryOffer(DomainTestKit.At(3), B, A, inventoryB, 1, 1, out _);

        Assert.True(registry.TryGetSession(A, out var bumped));
        Assert.False(bumped.ConfirmedA);
        Assert.False(bumped.ConfirmedB);
        Assert.Equal(confirmedVersion + 1, bumped.Version);

        // A client that still names the version it saw before the new offer is refused and confirms
        // nothing, so the player never confirms an offer set they did not see.
        Assert.False(registry.TryConfirm(DomainTestKit.At(4), A, B, confirmedVersion, out var stale));
        Assert.Equal(TradeFailure.OfferChanged, stale);
        Assert.True(registry.TryGetSession(A, out var unchanged));
        Assert.False(unchanged.ConfirmedA);
        Assert.False(unchanged.ConfirmedB);
        Assert.Equal(TradeState.Offering, unchanged.State);

        // Confirming the current version works and needs both sides on that same version.
        Assert.True(registry.TryConfirm(DomainTestKit.At(5), A, B, bumped.Version, out _));
        Assert.True(registry.TryGetSession(A, out var confirmedA));
        Assert.True(confirmedA.ConfirmedA);
        Assert.False(confirmedA.ConfirmedB);

        Assert.True(registry.TryConfirm(DomainTestKit.At(6), B, A, bumped.Version, out _));
        Assert.True(registry.TryGetSession(A, out var complete));
        Assert.Equal(TradeState.Confirmed, complete.State);

        Assert.True(
            registry.TryCommit(
                DomainTestKit.Content(),
                DomainTestKit.At(7),
                trade,
                inventoryA,
                inventoryB,
                out _,
                out var failure
            )
        );
        Assert.Equal(TradeFailure.None, failure);
    }

    /// <summary>Only one session can target a player at a time, even from different inviters.</summary>
    [Fact]
    public void Invite_collision_is_rejected_for_the_second_inviter()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();

        Assert.True(registry.TryInvite(DomainTestKit.At(0), A, HandleA, C, HandleC, out _));
        Assert.False(registry.TryInvite(DomainTestKit.At(0), B, HandleB, C, HandleC, out var failure));
        Assert.Equal(TradeFailure.AlreadyTrading, failure);

        // The first session is untouched and the collision left no second session behind.
        Assert.True(registry.TryGetSession(A, out var first));
        Assert.Equal(TradeState.Inviting, first.State);
        Assert.False(registry.TryGetSession(B, out _));
        Assert.Equal(1, registry.ActiveSessionCount);
    }

    /// <summary>Two sessions can reserve the same slot index in their own inventories independently.</summary>
    [Fact]
    public void Two_trades_reserve_the_same_slot_index_independently()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryC = DomainTestKit.Inventory((InventoryTestKit.Elixir, 3));

        var first = OpenSession(registry);
        Assert.True(registry.TryInvite(DomainTestKit.At(0), C, HandleC, D, HandleD, out _));
        Assert.True(registry.TryAccept(DomainTestKit.At(0), D, C, out _));

        Assert.True(registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _));
        Assert.True(registry.TryOffer(DomainTestKit.At(1), C, D, inventoryC, 0, 3, out _));

        Assert.True(registry.IsSlotReserved(A, 0));
        Assert.True(registry.IsSlotReserved(C, 0));

        Assert.True(registry.TryCancel(DomainTestKit.At(2), A, B, out _));
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.True(registry.IsSlotReserved(C, 0));

        Assert.True(registry.TryGetSession(C, out var second));
        Assert.NotEqual(first, second.Id);
    }

    /// <summary>Trade identities are deterministic for a seed and a command sequence.</summary>
    [Fact]
    public void Trade_ids_are_deterministic()
    {
        var (first, _) = DomainTestKit.NewTradeRegistry();
        var (sameSeed, _) = DomainTestKit.NewTradeRegistry();
        var (otherSeed, _) = DomainTestKit.NewTradeRegistry(idSeed: 99);

        Assert.True(first.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out _));
        Assert.True(sameSeed.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out _));
        Assert.True(otherSeed.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out _));

        Assert.True(first.TryGetSession(A, out var firstView));
        Assert.True(sameSeed.TryGetSession(A, out var sameSeedView));
        Assert.True(otherSeed.TryGetSession(A, out var otherSeedView));

        Assert.Equal(firstView.Id, sameSeedView.Id);
        Assert.NotEqual(firstView.Id, otherSeedView.Id);
    }

    /// <summary>The fact ring holds at least one fact per session slot.</summary>
    [Fact]
    public void Change_capacity_covers_every_session_slot()
    {
        Assert.True(TradeRegistry.ChangeCapacity >= TradeRegistry.SessionCapacity);
    }

    /// <summary>Expiring a full session table in one advance keeps every terminal fact.</summary>
    [Fact]
    public void Batch_expiry_keeps_every_terminal_fact_without_dropping()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();

        for (var index = 0; index < TradeRegistry.SessionCapacity; index++)
        {
            var actor = DomainTestKit.Key(10_000 + (index * 2));
            var target = DomainTestKit.Key(10_001 + (index * 2));
            var actorHandle = new EntityHandle((uint)(index * 2), 1);
            var targetHandle = new EntityHandle((uint)((index * 2) + 1), 1);
            Assert.True(
                registry.TryInvite(DomainTestKit.At(0), actor, actorHandle, target, targetHandle, out var failure)
            );
            Assert.Equal(TradeFailure.None, failure);
        }

        // Drain the invite facts so the ring starts empty for the expiry batch.
        Span<TradeChangeFact> buffer = stackalloc TradeChangeFact[TradeRegistry.ChangeCapacity];
        Assert.Equal(TradeRegistry.SessionCapacity, registry.DrainPendingChanges(buffer));

        var transitions = registry.Advance(DomainTestKit.At(TradeRules.Default.InviteExpiryTicks));

        Assert.Equal(TradeRegistry.SessionCapacity, transitions);
        Assert.Equal(0, registry.DroppedChangeCount);
        Assert.Equal(TradeRegistry.SessionCapacity, registry.PendingChangeCount);
        var count = registry.DrainPendingChanges(buffer);
        Assert.Equal(TradeRegistry.SessionCapacity, count);
        for (var index = 0; index < count; index++)
        {
            Assert.Equal(TradeChangeKind.Expired, buffer[index].Kind);
        }
    }

    /// <summary>Overflowing the undrained fact ring drops the oldest facts and counts them.</summary>
    [Fact]
    public void Overflowing_the_fact_ring_counted_dropped_facts()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventory = DomainTestKit.Inventory(
            (InventoryTestKit.Gold, 5),
            (InventoryTestKit.Elixir, 3),
            (InventoryTestKit.Rock, 2)
        );

        for (var index = 0; index < TradeRegistry.SessionCapacity; index++)
        {
            var actor = DomainTestKit.Key(20_000 + (index * 2));
            var target = DomainTestKit.Key(20_001 + (index * 2));
            Assert.True(
                registry.TryInvite(
                    DomainTestKit.At(0),
                    actor,
                    new EntityHandle((uint)(index * 2), 2),
                    target,
                    new EntityHandle((uint)((index * 2) + 1), 2),
                    out _
                )
            );
            Assert.True(registry.TryAccept(DomainTestKit.At(0), target, actor, out _));
        }

        Span<TradeChangeFact> buffer = stackalloc TradeChangeFact[TradeRegistry.ChangeCapacity];
        Assert.Equal(TradeRegistry.ChangeCapacity, registry.DrainPendingChanges(buffer));

        // Two offers per session fill the ring exactly; one more fact drops the oldest.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var index = 0; index < TradeRegistry.SessionCapacity; index++)
            {
                var actor = DomainTestKit.Key(20_000 + (index * 2));
                var target = DomainTestKit.Key(20_001 + (index * 2));
                Assert.True(registry.TryOffer(DomainTestKit.At(1), actor, target, inventory, pass, 1, out _));
            }
        }

        Assert.Equal(0, registry.DroppedChangeCount);
        Assert.Equal(TradeRegistry.ChangeCapacity, registry.PendingChangeCount);

        Assert.True(
            registry.TryOffer(
                DomainTestKit.At(2),
                DomainTestKit.Key(20_000),
                DomainTestKit.Key(20_001),
                inventory,
                2,
                1,
                out _
            )
        );
        Assert.Equal(1, registry.DroppedChangeCount);
        Assert.Equal(TradeRegistry.ChangeCapacity, registry.PendingChangeCount);
    }

    /// <summary>Counts one item across every slot of an inventory.</summary>
    private static int Count(in InventoryState inventory, ContentId<Content.Definitions.Items.ItemDefinition> item)
    {
        var total = 0;
        var slots = inventory.Slots;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty && slots[index].Item.Equals(item))
            {
                total += slots[index].Amount;
            }
        }

        return total;
    }

    /// <summary>Opens one A-to-B session and returns its identity.</summary>
    private static TradeId OpenSession(TradeRegistry registry)
    {
        Assert.True(registry.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out _));
        Assert.True(registry.TryAccept(DomainTestKit.At(0), B, A, out _));
        Assert.True(registry.TryGetSession(A, out var session));
        return session.Id;
    }

    /// <summary>Reads the identity of the session a participant is in.</summary>
    private static TradeId SessionOf(TradeRegistry registry, EntityKey participant)
    {
        Assert.True(registry.TryGetSession(participant, out var session));
        return session.Id;
    }
}
